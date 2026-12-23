using EDUERP.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EDUERP.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    public static async Task ApplyAsync(IServiceProvider services,IConfiguration configuration,ILogger logger,CancellationToken cancellationToken=default)
    {
        if(!configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))return;
        var connection=configuration.GetConnectionString("Migrations");
        if(string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("ConnectionStrings:Migrations is required when Database:ApplyMigrationsOnStartup is enabled.");
        var options=new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        await using var db=new AppDbContext(options,new MigrationTenantContext());
        logger.LogInformation("Applying EDUERP database migrations.");
        await db.Database.MigrateAsync(cancellationToken);
        logger.LogInformation("EDUERP database migrations are up to date.");
    }

    private sealed class MigrationTenantContext : ICurrentTenant
    {
        public Guid? TenantId=>null;public Guid? BranchId=>null;public Guid? UserId=>null;public bool IsPlatformAdmin=>true;
    }
}
