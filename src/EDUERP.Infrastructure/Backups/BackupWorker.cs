using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Persistence;
using EDUERP.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EDUERP.Infrastructure.Backups;

public sealed class BackupWorker(IServiceScopeFactory scopeFactory,ILogger<BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopeFactory.CreateAsyncScope();
                using var system=scope.ServiceProvider.GetRequiredService<ITenantScopeSetter>().BeginScope(null,null,null,true);
                var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var executor=scope.ServiceProvider.GetRequiredService<IEncryptedBackupService>();
                await using var transaction=await db.Database.BeginTransactionAsync(stoppingToken);
                var jobs=await db.BackupJobs.FromSqlRaw("""
                    SELECT * FROM backup_jobs
                    WHERE status='Queued'
                    ORDER BY created_at
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """).ToListAsync(stoppingToken);
                if(jobs.Count==0){await transaction.CommitAsync(stoppingToken);await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);continue;}
                var job=jobs[0];job.Status="Running";await db.SaveChangesAsync(stoppingToken);await transaction.CommitAsync(stoppingToken);
                try
                {
                    var artifact=await executor.CreateAsync(job.Id,stoppingToken);
                    job.BackupKey=artifact.StorageKey;job.Sha256=artifact.Sha256;job.SizeBytes=artifact.SizeBytes;
                    job.Status="Completed";job.CompletedAt=DateTimeOffset.UtcNow;job.FailureCode=null;
                }
                catch(Exception exception) when(!stoppingToken.IsCancellationRequested)
                {
                    job.Status="Failed";job.FailureCode=exception is AppException app?app.Code:"backup-execution-failed";
                    logger.LogError(exception,"Backup job {BackupJobId} failed.",job.Id);
                }
                await db.SaveChangesAsync(stoppingToken);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception exception)
            {
                logger.LogError(exception,"Backup worker cycle failed.");
                await Task.Delay(TimeSpan.FromSeconds(20),stoppingToken);
            }
        }
    }
}
