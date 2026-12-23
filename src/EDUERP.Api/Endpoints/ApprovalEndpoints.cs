using System.Security.Claims;
using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Api.Endpoints;

public sealed record CreateApprovalRequest(string ModuleCode,Guid ResourceId,string RequestedForRole,string Summary);
public sealed record ApprovalDecisionRequest(string Decision,string Reason,int Version);

public static class ApprovalEndpoints
{
    public static IEndpointRouteBuilder MapApprovalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/v1/approvals").WithTags("Approvals & Workflows");
        group.MapGet("",async(AppDbContext db,CancellationToken ct)=>
        {
            var items=await db.ApprovalRequests.AsNoTracking().OrderByDescending(x=>x.CreatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(items);
        }).RequireAuthorization("permission:EDU-025:read");
        group.MapPost("",async(CreateApprovalRequest request,AppDbContext db,ICurrentTenant tenant,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.TenantId is null||tenant.UserId is null)throw new AppException("tenant-context-required","A verified tenant is required.",401);
            var module=ModuleCatalog.Get(request.ModuleCode);
            if(request.ResourceId==Guid.Empty||string.IsNullOrWhiteSpace(request.RequestedForRole)||string.IsNullOrWhiteSpace(request.Summary))
                throw new AppException("approval-invalid","Module, resource, approver role and summary are required.",422);
            var entity=new ApprovalRequest
            {
                TenantId=tenant.TenantId.Value,BranchId=tenant.BranchId,
                Reference=$"APR-{DateTimeOffset.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}"[..25],
                ModuleCode=module.Code,ResourceId=request.ResourceId,RequestedBy=tenant.UserId.Value,
                RequestedForRole=request.RequestedForRole.Trim(),Summary=request.Summary.Trim(),State="Pending"
            };
            db.ApprovalRequests.Add(entity);await db.SaveChangesAsync(ct);
            await audit.WriteAsync("approval.request.created","approval",entity.Id.ToString(),new{entity.Reference,entity.ModuleCode},ct);
            return Results.Created($"/api/v1/approvals/{entity.Id}",entity);
        }).RequireAuthorization("permission:EDU-025:create");
        group.MapPost("/{id:guid}/decision",async(Guid id,ApprovalDecisionRequest request,AppDbContext db,ICurrentTenant tenant,ClaimsPrincipal principal,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.UserId is null)throw new AppException("authentication-required","Authentication is required.",401);
            var approval=await db.ApprovalRequests.FirstOrDefaultAsync(x=>x.Id==id,ct)
                ??throw new AppException("approval-not-found","Approval request was not found in the active tenant scope.",404);
            if(approval.RequestedBy==tenant.UserId)throw new AppException("separation-of-duties","The requester cannot decide their own approval.",403);
            if(approval.State!="Pending")throw new AppException("approval-state-conflict","Only pending approvals can receive a decision.",409);
            if(approval.Version!=request.Version)throw new ConcurrencyConflictException("Approval request changed. Refresh before deciding.");
            var role=principal.FindFirstValue("edu_role")??"";
            if(!role.Equals("InstitutionAdmin",StringComparison.OrdinalIgnoreCase)&&!role.Equals("PlatformAdmin",StringComparison.OrdinalIgnoreCase)&&!role.Equals(approval.RequestedForRole,StringComparison.OrdinalIgnoreCase))
                throw new AppException("approver-ineligible","The active role is not eligible for this approval.",403);
            var decision=request.Decision.Trim().ToLowerInvariant();
            if(decision is not("approve" or "reject")||string.IsNullOrWhiteSpace(request.Reason)||request.Reason.Trim().Length<12)
                throw new AppException("approval-decision-invalid","Choose approve or reject and provide a reason of at least 12 characters.",422);
            await using var transaction=await db.Database.BeginTransactionAsync(ct);
            approval.State=decision=="approve"?"Approved":"Rejected";approval.DecidedAt=DateTimeOffset.UtcNow;approval.Version++;
            db.ApprovalDecisions.Add(new ApprovalDecision{TenantId=approval.TenantId,BranchId=approval.BranchId,ApprovalRequestId=approval.Id,DecidedBy=tenant.UserId.Value,Decision=approval.State,Reason=request.Reason.Trim()});
            await db.SaveChangesAsync(ct);await transaction.CommitAsync(ct);
            await audit.WriteAsync("approval.request.decided","approval",approval.Id.ToString(),new{approval.State,Reason=request.Reason.Trim()},ct);
            return Results.Ok(approval);
        }).RequireAuthorization("permission:EDU-025:approve");
        group.MapGet("/{id:guid}/history",async(Guid id,AppDbContext db,CancellationToken ct)=>
        {
            var exists=await db.ApprovalRequests.AnyAsync(x=>x.Id==id,ct);
            if(!exists)return Results.NotFound();
            return Results.Ok(await db.ApprovalDecisions.AsNoTracking().Where(x=>x.ApprovalRequestId==id).OrderBy(x=>x.CreatedAt).ToListAsync(ct));
        }).RequireAuthorization("permission:EDU-025:read");
        return endpoints;
    }
}
