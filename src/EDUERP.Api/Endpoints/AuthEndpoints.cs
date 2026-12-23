using System.Security.Claims;
using EDUERP.Infrastructure.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace EDUERP.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth=endpoints.MapGroup("/api/v1/auth").WithTags("Authentication");
        auth.MapPost("/bootstrap",async(BootstrapRequest request,AuthService service,HttpContext context,CancellationToken ct)=>
            Results.Ok(await service.BootstrapAsync(request,context.Connection.RemoteIpAddress?.ToString()??"unknown",ct)))
            .AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/login",async(LoginRequest request,AuthService service,HttpContext context,CancellationToken ct)=>
        {
            var result=await service.LoginAsync(request,context.Connection.RemoteIpAddress?.ToString()??"unknown",ct);
            return result.RequiresTwoFactor?Results.Json(new{twoFactorRequired=true},statusCode:202):Results.Ok(result.Tokens);
        }).AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/refresh",async(RefreshRequest request,AuthService service,HttpContext context,CancellationToken ct)=>
            Results.Ok(await service.RefreshAsync(request.RefreshToken,context.Connection.RemoteIpAddress?.ToString()??"unknown",ct)))
            .AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/logout",async(RefreshRequest request,AuthService service,CancellationToken ct)=>
        {
            await service.RevokeAsync(request.RefreshToken,ct);return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/password/forgot",async(PasswordForgotRequest request,AuthService service,CancellationToken ct)=>
        {
            await service.ForgotPasswordAsync(request.Email,ct);
            return Results.Accepted(value:new{message="If the account exists, password recovery instructions will be sent."});
        }).AllowAnonymous().RequireRateLimiting("auth");
        auth.MapPost("/password/reset",async(PasswordResetRequest request,AuthService service,CancellationToken ct)=>
        {
            await service.ResetPasswordAsync(request,ct);return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("auth");
        auth.MapGet("/mfa/setup",async(AuthService service,CancellationToken ct)=>Results.Ok(new{authenticatorUri=await service.BeginMfaSetupAsync(ct)})).RequireAuthorization();
        auth.MapPost("/mfa/enable",async(MfaVerifyRequest request,AuthService service,CancellationToken ct)=>
        {
            await service.EnableMfaAsync(request.Code,ct);return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/mfa/disable",async(DisableMfaRequest request,AuthService service,CancellationToken ct)=>
        {
            await service.DisableMfaAsync(request.Password,request.Code,ct);return Results.NoContent();
        }).RequireAuthorization();
        auth.MapGet("/me",(ClaimsPrincipal user)=>Results.Ok(new
        {
            userId=user.FindFirstValue(ClaimTypes.NameIdentifier)??user.FindFirstValue("sub"),
            email=user.FindFirstValue(ClaimTypes.Email),name=user.FindFirstValue(ClaimTypes.Name),
            tenantId=user.FindFirstValue("tenant_id"),branchId=user.FindFirstValue("branch_id"),role=user.FindFirstValue("edu_role")
        })).RequireAuthorization();
        return endpoints;
    }
}

public sealed record DisableMfaRequest(string Password,string Code);
