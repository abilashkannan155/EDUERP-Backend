using EDUERP.Application;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Infrastructure.Persistence;

public sealed class PermissionService(AppDbContext db) : IPermissionService
{
    public Task<bool> IsAllowedAsync(Guid userId,Guid tenantId,string roleCode,string moduleCode,string action,CancellationToken cancellationToken)
    {
        return db.RolePermissions.AsNoTracking().AnyAsync(x=>x.RoleCode==roleCode&&(x.ModuleCode==moduleCode||x.ModuleCode=="*")&&(x.Action==action||x.Action=="*"),cancellationToken);
    }
}
