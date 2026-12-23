using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Api.Endpoints;

public sealed record QueueNotificationRequest(string Channel,string Destination,string Subject,string Body);

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/v1/notifications").WithTags("Notifications");
        group.MapPost("",async(QueueNotificationRequest request,AppDbContext db,ICurrentTenant tenant,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.TenantId is null)throw new AppException("tenant-context-required","A verified tenant is required.",401);
            var channel=request.Channel.Trim().ToLowerInvariant();
            if(channel is not("email" or "sms" or "whatsapp" or "push"))throw new AppException("channel-unsupported","Supported channels are email, sms, whatsapp and push.",422);
            if(string.IsNullOrWhiteSpace(request.Destination)||request.Destination.Length>320||string.IsNullOrWhiteSpace(request.Body)||request.Body.Length>10000)
                throw new AppException("notification-invalid","Destination and a message of at most 10,000 characters are required.",422);
            var entity=new OutboxMessage{TenantId=tenant.TenantId.Value,BranchId=tenant.BranchId,Channel=channel,Destination=request.Destination.Trim(),Subject=request.Subject?.Trim()??"",Body=request.Body,Status="Pending"};
            db.OutboxMessages.Add(entity);await db.SaveChangesAsync(ct);
            await audit.WriteAsync("notification.queued","notification",entity.Id.ToString(),new{entity.Channel},ct);
            return Results.Accepted($"/api/v1/notifications/{entity.Id}",new{id=entity.Id,status=entity.Status});
        }).RequireAuthorization("permission:EDU-022:create");
        group.MapGet("/outbox",async(AppDbContext db,CancellationToken ct)=>
            Results.Ok(await db.OutboxMessages.AsNoTracking().OrderByDescending(x=>x.CreatedAt).Take(200).Select(x=>new{x.Id,x.Channel,x.Destination,x.Subject,x.Status,x.Attempts,x.NextAttemptAt,x.LastError,x.CreatedAt}).ToListAsync(ct)))
            .RequireAuthorization("permission:EDU-022:read");
        group.MapPost("/{id:guid}/retry",async(Guid id,AppDbContext db,CancellationToken ct)=>
        {
            var message=await db.OutboxMessages.FirstOrDefaultAsync(x=>x.Id==id,ct);
            if(message is null)return Results.NotFound();
            if(message.Status=="Processing")return Results.Conflict(new{code="notification-in-progress"});
            message.Status="Pending";message.NextAttemptAt=DateTimeOffset.UtcNow;message.LastError=null;
            await db.SaveChangesAsync(ct);return Results.Accepted(value:new{id=message.Id,status=message.Status});
        }).RequireAuthorization("permission:EDU-022:update");
        return endpoints;
    }
}
