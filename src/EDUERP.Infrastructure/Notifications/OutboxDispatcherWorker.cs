using EDUERP.Application;
using EDUERP.Infrastructure.Persistence;
using EDUERP.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EDUERP.Infrastructure.Notifications;

public sealed class OutboxDispatcherWorker(IServiceScopeFactory scopeFactory,ILogger<OutboxDispatcherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopeFactory.CreateAsyncScope();
                var tenantScope=scope.ServiceProvider.GetRequiredService<ITenantScopeSetter>();
                using var system=tenantScope.BeginScope(null,null,null,true);
                var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var dispatcher=scope.ServiceProvider.GetRequiredService<IChannelDispatcher>();
                await using var transaction=await db.Database.BeginTransactionAsync(stoppingToken);
                var messages=await db.OutboxMessages.FromSqlRaw("""
                    SELECT * FROM outbox_messages
                    WHERE (status IN ('Pending','Failed') AND next_attempt_at <= now())
                       OR (status='Processing' AND updated_at < now() - interval '5 minutes')
                    ORDER BY next_attempt_at
                    LIMIT 20
                    FOR UPDATE SKIP LOCKED
                    """).IgnoreQueryFilters().ToListAsync(stoppingToken);
                foreach(var message in messages){message.Status="Processing";message.Attempts++;}
                await db.SaveChangesAsync(stoppingToken);
                await transaction.CommitAsync(stoppingToken);

                foreach(var message in messages)
                {
                    try
                    {
                        await dispatcher.DispatchAsync(message.Channel,message.Destination,message.Subject,message.Body,stoppingToken);
                        message.Status="Delivered";message.LastError=null;
                    }
                    catch(Exception exception) when(!stoppingToken.IsCancellationRequested)
                    {
                        message.Status="Failed";message.LastError=exception.GetType().Name;
                        var delay=Math.Min(3600,Math.Pow(2,Math.Min(message.Attempts,10))*5);
                        message.NextAttemptAt=DateTimeOffset.UtcNow.AddSeconds(delay);
                        logger.LogWarning("Outbox delivery failed for {MessageId} on channel {Channel}; retry scheduled.",message.Id,message.Channel);
                    }
                    await db.SaveChangesAsync(stoppingToken);
                }
                if(messages.Count==0)await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception exception)
            {
                logger.LogError(exception,"Outbox dispatcher cycle failed.");
                await Task.Delay(TimeSpan.FromSeconds(10),stoppingToken);
            }
        }
    }
}
