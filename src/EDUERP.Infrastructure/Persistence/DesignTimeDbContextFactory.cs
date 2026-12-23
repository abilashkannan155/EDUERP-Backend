using EDUERP.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace EDUERP.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connection=Environment.GetEnvironmentVariable("EDUERP_MIGRATIONS_CONNECTION")
            ??"Host=localhost;Port=5432;Database=eduerp;Username=postgres;Password=postgres";
        var options=new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        return new AppDbContext(options,new DesignTimeTenantContext());
    }

    private sealed class DesignTimeTenantContext : ICurrentTenant
    {
        public Guid? TenantId=>null;public Guid? BranchId=>null;public Guid? UserId=>null;public bool IsPlatformAdmin=>true;
    }
}
