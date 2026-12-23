using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Api.Endpoints;

public sealed record CreateReportScheduleRequest(string Name,string DefinitionJson,string CronExpression);

public static class ReportingEndpoints
{
    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var reports=endpoints.MapGroup("/api/v1/reports").WithTags("Reporting");
        reports.MapGet("/summary",async(AppDbContext db,CancellationToken ct)=>
        {
            var values=await db.ModuleRecords.AsNoTracking().Where(x=>!x.IsDeleted).GroupBy(x=>x.ModuleCode)
                .Select(group=>new{moduleCode=group.Key,count=group.LongCount()}).OrderBy(x=>x.moduleCode).ToListAsync(ct);
            return Results.Ok(new{generatedAt=DateTimeOffset.UtcNow,modules=values,totalRecords=values.Sum(x=>x.count),source="authoritative-postgresql"});
        }).RequireAuthorization("permission:EDU-035:read");
        reports.MapGet("/schedules",async(AppDbContext db,CancellationToken ct)=>
            Results.Ok(await db.ReportSchedules.AsNoTracking().OrderBy(x=>x.Name).ToListAsync(ct)))
            .RequireAuthorization("permission:EDU-035:read");
        reports.MapPost("/schedules",async(CreateReportScheduleRequest request,AppDbContext db,ICurrentTenant tenant,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.TenantId is null||tenant.UserId is null)throw new AppException("tenant-context-required","A verified tenant is required.",401);
            if(string.IsNullOrWhiteSpace(request.Name)||request.Name.Length>160||string.IsNullOrWhiteSpace(request.DefinitionJson)||string.IsNullOrWhiteSpace(request.CronExpression))
                throw new AppException("report-schedule-invalid","Report name, definition and schedule are required.",422);
            using var definition=System.Text.Json.JsonDocument.Parse(request.DefinitionJson);
            if(definition.RootElement.ValueKind!=System.Text.Json.JsonValueKind.Object)throw new AppException("report-definition-invalid","Report definition must be a JSON object.",422);
            var schedule=new ReportSchedule{TenantId=tenant.TenantId.Value,BranchId=tenant.BranchId,Name=request.Name.Trim(),DefinitionJson=definition.RootElement.GetRawText(),CronExpression=request.CronExpression.Trim(),OwnerId=tenant.UserId.Value,IsEnabled=true,NextRunAt=null};
            db.ReportSchedules.Add(schedule);await db.SaveChangesAsync(ct);
            await audit.WriteAsync("report.schedule.created","report-schedule",schedule.Id.ToString(),new{schedule.Name},ct);
            return Results.Created($"/api/v1/reports/schedules/{schedule.Id}",schedule);
        }).RequireAuthorization("permission:EDU-035:create");
        reports.MapGet("/runs",async(AppDbContext db,CancellationToken ct)=>
            Results.Ok(await db.ReportRuns.AsNoTracking().OrderByDescending(x=>x.CreatedAt).Take(100).ToListAsync(ct)))
            .RequireAuthorization("permission:EDU-035:read");
        return endpoints;
    }
}
