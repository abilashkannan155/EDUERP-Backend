using EDUERP.Application;
using EDUERP.Infrastructure.Documents;
using EDUERP.Infrastructure.Identity;
using EDUERP.Infrastructure.Notifications;
using EDUERP.Infrastructure.Payments;
using EDUERP.Infrastructure.Persistence;
using EDUERP.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EDUERP.Infrastructure;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services,IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<CurrentTenantAccessor>();
        services.AddScoped<ICurrentTenant>(sp=>sp.GetRequiredService<CurrentTenantAccessor>());
        services.AddScoped<ITenantScopeSetter>(sp=>sp.GetRequiredService<CurrentTenantAccessor>());
        services.AddScoped<TenantConnectionInterceptor>();
        var connection=configuration.GetConnectionString("Default")
            ??throw new InvalidOperationException("ConnectionStrings:Default must be configured.");
        services.AddDbContext<AppDbContext>((sp,options)=>
            options.UseNpgsql(connection,np=>np.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>()));
        services.AddScoped<IApplicationDbContext>(sp=>sp.GetRequiredService<AppDbContext>());
        services.AddIdentityCore<AppUser>(options=>
        {
            options.Password.RequiredLength=14;
            options.Password.RequireDigit=true;
            options.Password.RequireUppercase=true;
            options.Password.RequireLowercase=true;
            options.Password.RequireNonAlphanumeric=true;
            options.Lockout.MaxFailedAccessAttempts=5;
            options.Lockout.DefaultLockoutTimeSpan=TimeSpan.FromMinutes(15);
            options.User.RequireUniqueEmail=true;
        }).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
        services.AddScoped<IPermissionService,PermissionService>();
        services.AddScoped<IAuditWriter,AuditWriter>();
        services.AddScoped<AuthService>();
        services.AddScoped<IEmailSender,SmtpEmailSender>();
        services.AddHttpClient<IPaymentGateway,RazorpayPaymentGateway>();
        services.AddScoped<IDocumentStorage,LocalDocumentStorage>();
        services.AddScoped<IFileScanner,ClamAvFileScanner>();
        services.AddScoped<IDocumentSignatureService,RsaDocumentSignatureService>();
        services.AddHttpClient<IChannelDispatcher,ChannelDispatcher>();
        services.AddHostedService<OutboxDispatcherWorker>();
        return services;
    }
}
