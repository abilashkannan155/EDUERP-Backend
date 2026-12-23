using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EDUERP.Application;
using EDUERP.Domain;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Infrastructure.Persistence;

public sealed class AuditWriter(AppDbContext db,ICurrentTenant tenant,IHttpContextAccessor httpContextAccessor) : IAuditWriter
{
    public async Task WriteAsync(string action,string resourceType,string resourceId,object? payload,CancellationToken cancellationToken)
    {
        if(tenant.TenantId is null)throw new InvalidOperationException("Audit writes require a tenant scope.");
        await using var transaction=await db.Database.BeginTransactionAsync(cancellationToken);
        var tenantKey=tenant.TenantId.Value.ToString();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({tenantKey},0))",cancellationToken);
        var previous=await db.AuditEvents.IgnoreQueryFilters().Where(x=>x.TenantId==tenant.TenantId).OrderByDescending(x=>x.CreatedAt).Select(x=>x.EntryHash).FirstOrDefaultAsync(cancellationToken)??"";
        var correlation=httpContextAccessor.HttpContext?.TraceIdentifier??Guid.NewGuid().ToString("N");
        var created=DateTimeOffset.UtcNow;
        var payloadJson=JsonSerializer.Serialize(payload??new{});
        var canonical=string.Join("|",previous,tenantKey,tenant.UserId?.ToString()??"",action,resourceType,resourceId,created.ToString("O"),payloadJson);
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        db.AuditEvents.Add(new AuditEvent{TenantId=tenant.TenantId.Value,BranchId=tenant.BranchId,ActorId=tenant.UserId,Action=action,ResourceType=resourceType,ResourceId=resourceId,CorrelationId=correlation,PayloadJson=payloadJson,PreviousHash=previous,EntryHash=hash,CreatedAt=created});
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
