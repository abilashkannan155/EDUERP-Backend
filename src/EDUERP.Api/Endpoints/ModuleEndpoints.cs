using System.Text.Json;
using EDUERP.Application;
using EDUERP.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using EDUERP.Infrastructure.Persistence;

namespace EDUERP.Api.Endpoints;

public sealed record CreateModuleRecordRequest(string Title,JsonElement Data,Guid? BranchId);
public sealed record UpdateModuleRecordRequest(string Title,JsonElement Data,int? Version);

public static class ModuleEndpoints
{
    public static IEndpointRouteBuilder MapModuleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        foreach(var module in ModuleCatalog.All)
        {
            var group=endpoints.MapGroup("/api/v1/"+module.Resource).WithTags(module.Code+" "+module.Name);
            group.MapGet("",async(int? page,int? pageSize,string? search,ISender sender,CancellationToken ct)=>
                Results.Ok(await sender.Send(new ListModuleRecordsQuery(module.Code,page??1,pageSize??25,search),ct)))
                .RequireAuthorization($"permission:{module.Code}:read");
            group.MapGet("/{id:guid}",async(Guid id,AppDbContext db,CancellationToken ct)=>
            {
                var record=await db.ModuleRecords.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.ModuleCode==module.Code&&!x.IsDeleted,ct);
                return record is null?Results.NotFound():Results.Ok(ToDto(record));
            }).RequireAuthorization($"permission:{module.Code}:read");
            group.MapPost("",async(CreateModuleRecordRequest request,HttpContext context,ISender sender,CancellationToken ct)=>
            {
                var dto=await sender.Send(new CreateModuleRecordCommand(module.Code,request.Title,request.Data,request.BranchId,context.Request.Headers["Idempotency-Key"].FirstOrDefault()),ct);
                return Results.Created(context.Request.Path+"/"+dto.Id,dto);
            }).RequireAuthorization($"permission:{module.Code}:create");
            group.MapPut("/{id:guid}",async(Guid id,UpdateModuleRecordRequest request,HttpContext context,ISender sender,CancellationToken ct)=>
            {
                var version=ParseVersion(context.Request.Headers["If-Match"].FirstOrDefault())??request.Version;
                if(version is null)return Results.Problem("If-Match record version is required.",statusCode:428);
                var dto=await sender.Send(new UpdateModuleRecordCommand(module.Code,id,request.Title,request.Data,version.Value),ct);
                context.Response.Headers.ETag=$"\"{dto.Version}\"";
                return Results.Ok(dto);
            }).RequireAuthorization($"permission:{module.Code}:update");
            group.MapDelete("/{id:guid}",async(Guid id,HttpContext context,ISender sender,CancellationToken ct)=>
            {
                var version=ParseVersion(context.Request.Headers["If-Match"].FirstOrDefault());
                if(version is null)return Results.Problem("If-Match record version is required.",statusCode:428);
                await sender.Send(new DeleteModuleRecordCommand(module.Code,id,version.Value),ct);
                return Results.NoContent();
            }).RequireAuthorization($"permission:{module.Code}:delete");
        }
        return endpoints;
    }

    private static int? ParseVersion(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw))return null;
        return int.TryParse(raw.Trim().Trim('"'),out var value)&&value>0?value:null;
    }

    private static ModuleRecordDto ToDto(ModuleRecord x)=>
        new(x.Id,x.ModuleCode,x.Title,x.Data.RootElement.Clone(),x.Version,x.CreatedAt,x.UpdatedAt,x.BranchId);
}
