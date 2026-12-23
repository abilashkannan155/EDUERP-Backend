using System.Data.Common;
using EDUERP.Application;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EDUERP.Infrastructure.Persistence;

public sealed class TenantConnectionInterceptor(ICurrentTenant tenant) : DbConnectionInterceptor
{
    public override async Task ConnectionOpenedAsync(DbConnection connection,ConnectionEndEventData eventData,CancellationToken cancellationToken=default)
    {
        await using var command=connection.CreateCommand();
        command.CommandText="SELECT set_config('app.tenant_id', @tenant_id, false), set_config('app.branch_id', @branch_id, false), set_config('app.is_platform_admin', @platform_admin, false)";
        Add(command,"tenant_id",tenant.TenantId?.ToString()??"");
        Add(command,"branch_id",tenant.BranchId?.ToString()??"");
        Add(command,"platform_admin",tenant.IsPlatformAdmin?"true":"false");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Add(DbCommand command,string name,string value)
    {
        var parameter=command.CreateParameter();parameter.ParameterName=name;parameter.Value=value;command.Parameters.Add(parameter);
    }
}
