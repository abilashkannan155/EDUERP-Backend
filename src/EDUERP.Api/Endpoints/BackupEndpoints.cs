using System.Security.Claims;
using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Backups;
using EDUERP.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Api.Endpoints;

public sealed record RestoreBackupRequest(string Confirmation);

public static class BackupEndpoints
{
    public static IEndpointRouteBuilder MapBackupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/v1/backup/jobs").WithTags("Backup & Recovery");
        group.MapPost("",async(AppDbContext db,ICurrentTenant tenant,ClaimsPrincipal user,IAuditWriter audit,CancellationToken ct)=>
        {
            if(!user.HasClaim("platform_admin","true"))throw new AppException("platform-admin-required","Only platform administrators can create a full database backup.",403);
            if(tenant.TenantId is null||tenant.UserId is null)throw new AppException("platform-tenant-required","Platform tenant context is required.",401);
            var job=new BackupJob{TenantId=tenant.TenantId.Value,RequestedBy=tenant.UserId.Value,Status="Queued"};
            db.BackupJobs.Add(job);await db.SaveChangesAsync(ct);
            await audit.WriteAsync("backup.job.queued","backup-job",job.Id.ToString(),new{},ct);
            return Results.Accepted($"/api/v1/backup/jobs/{job.Id}",new{id=job.Id,status=job.Status});
        }).RequireAuthorization("permission:EDU-034:create");
        group.MapGet("",async(AppDbContext db,CancellationToken ct)=>
            Results.Ok(await db.BackupJobs.AsNoTracking().OrderByDescending(x=>x.CreatedAt).Take(50).ToListAsync(ct)))
            .RequireAuthorization("permission:EDU-034:read");
        group.MapPost("/{id:guid}/restore",async(Guid id,RestoreBackupRequest request,AppDbContext db,ClaimsPrincipal user,IEncryptedBackupService backup,IAuditWriter audit,CancellationToken ct)=>
        {
            if(!user.HasClaim("platform_admin","true"))throw new AppException("platform-admin-required","Only platform administrators can restore database backups.",403);
            var job=await db.BackupJobs.FirstOrDefaultAsync(x=>x.Id==id&&x.Status=="Completed",ct)
                ??throw new AppException("backup-not-found","A completed backup job was not found.",404);
            await backup.RestoreIsolatedAsync(job,request.Confirmation,ct);
            await audit.WriteAsync("backup.restore.completed","backup-job",job.Id.ToString(),new{target="isolated"},ct);
            return Results.Ok(new{restored=true,target="isolated",jobId=job.Id});
        }).RequireAuthorization("permission:EDU-034:approve");
        return endpoints;
    }
}
