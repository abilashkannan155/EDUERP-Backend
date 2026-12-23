using System.Security.Claims;
using EDUERP.Application;

namespace EDUERP.Infrastructure.Tenancy;

public sealed class CurrentTenantAccessor(IHttpContextAccessor httpContextAccessor) : ICurrentTenant,ITenantScopeSetter
{
    private readonly AsyncLocal<ScopeSnapshot?> _override=new();
    public Guid? TenantId=>ReadGuid("tenant_id",x=>x.TenantId);
    public Guid? BranchId=>ReadGuid("branch_id",x=>x.BranchId);
    public Guid? UserId=>ReadGuid(ClaimTypes.NameIdentifier,x=>x.UserId)??ReadGuid("sub",x=>x.UserId);
    public bool IsPlatformAdmin=>_override.Value?.IsPlatformAdmin??(httpContextAccessor.HttpContext?.User.HasClaim("platform_admin","true")??false);

    public IDisposable BeginScope(Guid? tenantId,Guid? branchId,Guid? userId,bool isPlatformAdmin=false)
    {
        var previous=_override.Value;
        _override.Value=new ScopeSnapshot(true,tenantId,branchId,userId,isPlatformAdmin);
        return new ScopeLease(()=>_override.Value=previous);
    }

    private Guid? ReadGuid(string claim,Func<ScopeSnapshot,Guid?> selector)
    {
        var current=_override.Value;
        if(current?.IsSet==true)return selector(current);
        var value=httpContextAccessor.HttpContext?.User.FindFirstValue(claim);
        return Guid.TryParse(value,out var parsed)?parsed:null;
    }

    private sealed record ScopeSnapshot(bool IsSet,Guid? TenantId,Guid? BranchId,Guid? UserId,bool IsPlatformAdmin);
    private sealed class ScopeLease(Action dispose):IDisposable
    {
        private Action? _dispose=dispose;
        public void Dispose()=>Interlocked.Exchange(ref _dispose,null)?.Invoke();
    }
}
