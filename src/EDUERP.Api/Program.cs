using System.Text;
using EDUERP.Api.Authorization;
using EDUERP.Api.Endpoints;
using EDUERP.Application;
using EDUERP.Infrastructure;
using EDUERP.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;

var builder=WebApplication.CreateBuilder(args);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var signingKey=builder.Configuration["Jwt:SigningKey"];
if(string.IsNullOrWhiteSpace(signingKey)||Encoding.UTF8.GetByteCount(signingKey)<32)
    throw new InvalidOperationException("Jwt:SigningKey must be configured with at least 32 bytes of random secret material.");
var issuer=builder.Configuration["Jwt:Issuer"]??"EDUERP";
var audience=builder.Configuration["Jwt:Audience"]??"EDUERP.Client";
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options=>
{
    options.MapInboundClaims=false;
    options.TokenValidationParameters=new TokenValidationParameters
    {
        ValidateIssuer=true,ValidIssuer=issuer,
        ValidateAudience=true,ValidAudience=audience,
        ValidateIssuerSigningKey=true,IssuerSigningKey=new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
        ValidateLifetime=true,ClockSkew=TimeSpan.FromSeconds(30),
        NameClaimType="name",RoleClaimType="role"
    };
});
builder.Services.AddSingleton<IAuthorizationPolicyProvider,ModulePermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler,ModulePermissionHandler>();
builder.Services.AddAuthorization(options=>
{
    options.FallbackPolicy=new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});
builder.Services.AddRateLimiter(options=>
{
    options.RejectionStatusCode=429;
    options.AddFixedWindowLimiter("auth",limiter=>
    {
        limiter.PermitLimit=12;limiter.Window=TimeSpan.FromMinutes(1);limiter.QueueLimit=0;
    });
});
var origins=builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()??[];
builder.Services.AddCors(options=>options.AddPolicy("frontend",policy=>
{
    if(origins.Length>0)policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
}));
builder.Services.AddHealthChecks();

var app=builder.Build();
app.UseExceptionHandler(handler=>handler.Run(async context=>
{
    var exception=context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var status=exception switch
    {
        AppException appException=>appException.StatusCode,
        ConcurrencyConflictException=>409,
        Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException=>409,
        Microsoft.EntityFrameworkCore.DbUpdateException=>409,
        _=>500
    };
    var code=exception switch
    {
        AppException appException=>appException.Code,
        ConcurrencyConflictException=>"concurrency-conflict",
        Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException=>"concurrency-conflict",
        Microsoft.EntityFrameworkCore.DbUpdateException=>"data-write-conflict",
        _=>"unexpected-error"
    };
    var message=exception switch
    {
        AppException appException=>appException.Message,
        ConcurrencyConflictException conflict=>conflict.Message,
        _=>"The request could not be completed. Use the correlation reference when contacting support."
    };
    context.Response.StatusCode=status;
    context.Response.ContentType="application/problem+json";
    await context.Response.WriteAsJsonAsync(new
    {
        type="about:blank",title=message,status,code,correlationId=context.TraceIdentifier
    },context.RequestAborted);
}));
app.Use(async(context,next)=>
{
    context.Response.OnStarting(()=>
    {
        context.Response.Headers["X-Content-Type-Options"]="nosniff";
        context.Response.Headers["Referrer-Policy"]="no-referrer";
        context.Response.Headers["X-Frame-Options"]="DENY";
        context.Response.Headers["Cache-Control"]="no-store";
        return Task.CompletedTask;
    });
    await next();
});
app.UseCors("frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if(app.Environment.IsDevelopment()||builder.Configuration.GetValue<bool>("OpenApi:Expose"))
{
    app.MapOpenApi().AllowAnonymous();
}
app.MapGet("/health/live",()=>Results.Ok(new{status="live",service="EDUERP.Api"})).AllowAnonymous();
app.MapGet("/health/ready",async(EDUERP.Infrastructure.Persistence.AppDbContext db,CancellationToken ct)=>
{
    var ready=await db.Database.CanConnectAsync(ct);
    return ready?Results.Ok(new{status="ready"}):Results.Problem("Database unavailable",statusCode:503);
}).AllowAnonymous();

await using(var scope=app.Services.CreateAsyncScope())
{
    var logger=scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseMigrator");
    await DatabaseMigrator.ApplyAsync(scope.ServiceProvider,builder.Configuration,logger);
}

app.MapAuthEndpoints();
app.MapModuleEndpoints();
app.MapApprovalEndpoints();
app.MapPaymentEndpoints();
app.MapDocumentEndpoints();
app.MapNotificationEndpoints();
app.MapReportingEndpoints();
app.MapBackupEndpoints();

app.Run();

public partial class Program { }
