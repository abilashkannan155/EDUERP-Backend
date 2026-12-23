using EDUERP.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace EDUERP.Api.Authorization;

public sealed record ModulePermissionRequirement(string ModuleCode,string Action) : IAuthorizationRequirement;

public sealed class ModulePermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        const string prefix="permission:";
        if(!policyName.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return base.GetPolicyAsync(policyName);
        var parts=policyName[prefix.Length..].Split(':',StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length!=2)return Task.FromResult<AuthorizationPolicy?>(null);
        var policy=new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new ModulePermissionRequirement(parts[0],parts[1])).Build();
        return Task.FromResult<AuthorizationPolicy?>(policy);
    }
}

public sealed class ModulePermissionHandler(IPermissionService permissions) : AuthorizationHandler<ModulePermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,ModulePermissionRequirement requirement)
    {
        var userValue=context.User.FindFirstValue(ClaimTypes.NameIdentifier)??context.User.FindFirstValue("sub");
        var tenantValue=context.User.FindFirstValue("tenant_id");
        var role=context.User.FindFirstValue("edu_role");
        if(!Guid.TryParse(userValue,out var userId)||!Guid.TryParse(tenantValue,out var tenantId)||string.IsNullOrWhiteSpace(role))return;
        if(await permissions.IsAllowedAsync(userId,tenantId,role,requirement.ModuleCode,requirement.Action,CancellationToken.None))
            context.Succeed(requirement);
    }
}
