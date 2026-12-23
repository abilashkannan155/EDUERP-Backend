using System.Text.Json;
using EDUERP.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EDUERP.Application;

public sealed record ModuleRecordDto(Guid Id,string ModuleCode,string Title,JsonElement Data,int Version,DateTimeOffset CreatedAt,DateTimeOffset? UpdatedAt,Guid? BranchId);
public sealed record PageDto<T>(IReadOnlyList<T> Items,int Page,int PageSize,long Total,bool HasMore);
public sealed record CreateModuleRecordCommand(string ModuleCode,string Title,JsonElement Data,Guid? BranchId,string? IdempotencyKey) : IRequest<ModuleRecordDto>;
public sealed record ListModuleRecordsQuery(string ModuleCode,int Page=1,int PageSize=25,string? Search=null) : IRequest<PageDto<ModuleRecordDto>>;
public sealed record UpdateModuleRecordCommand(string ModuleCode,Guid Id,string Title,JsonElement Data,int ExpectedVersion) : IRequest<ModuleRecordDto>;
public sealed record DeleteModuleRecordCommand(string ModuleCode,Guid Id,int ExpectedVersion) : IRequest;

public sealed class CreateModuleRecordHandler(IApplicationDbContext db,ICurrentTenant tenant,IAuditWriter audit) : IRequestHandler<CreateModuleRecordCommand,ModuleRecordDto>
{
    public async Task<ModuleRecordDto> Handle(CreateModuleRecordCommand request,CancellationToken cancellationToken)
    {
        var module=ModuleCatalog.Get(request.ModuleCode);
        if(tenant.TenantId is null||tenant.UserId is null) throw new AppException("tenant-context-required","A verified tenant session is required.",401);
        if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Length>240) throw new AppException("invalid-title","Title is required and must be at most 240 characters.",422);
        if(request.Data.ValueKind!=JsonValueKind.Object) throw new AppException("invalid-data","Record data must be a JSON object.",422);
        var payload=request.Data.GetRawText();
        if(System.Text.Encoding.UTF8.GetByteCount(payload)>1_048_576) throw new AppException("payload-too-large","Record data is limited to 1 MB.",413);
        if(tenant.BranchId is not null&&request.BranchId is not null&&tenant.BranchId!=request.BranchId)
            throw new AppException("branch-out-of-scope","The active account cannot create records in another branch.",403);
        var key=request.IdempotencyKey?.Trim();
        if(!string.IsNullOrWhiteSpace(key))
        {
            if(key.Length>120) throw new AppException("invalid-idempotency-key","Idempotency key is limited to 120 characters.",422);
            var existing=await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(x=>x.ModuleCode==module.Code&&x.Key==key&&x.ExpiresAt>DateTimeOffset.UtcNow,cancellationToken);
            if(existing is not null)
            {
                var oldRecord=await db.ModuleRecords.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==existing.RecordId,cancellationToken);
                if(oldRecord is not null) return ToDto(oldRecord);
            }
        }
        var entity=new ModuleRecord
        {
            TenantId=tenant.TenantId.Value,BranchId=request.BranchId??tenant.BranchId,
            ModuleCode=module.Code,Title=request.Title.Trim(),Data=JsonDocument.Parse(payload),CreatedBy=tenant.UserId.Value
        };
        db.ModuleRecords.Add(entity);
        if(!string.IsNullOrWhiteSpace(key))
            db.IdempotencyRecords.Add(new IdempotencyRecord{TenantId=entity.TenantId,BranchId=entity.BranchId,ModuleCode=module.Code,Key=key,RecordId=entity.Id,ExpiresAt=DateTimeOffset.UtcNow.AddDays(7)});
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync("module.record.created",module.Code,entity.Id.ToString(),new{entity.Title,entity.Version},cancellationToken);
        return ToDto(entity);
    }

    internal static ModuleRecordDto ToDto(ModuleRecord x)=>new(x.Id,x.ModuleCode,x.Title,x.Data.RootElement.Clone(),x.Version,x.CreatedAt,x.UpdatedAt,x.BranchId);
}

public sealed class ListModuleRecordsHandler(IApplicationDbContext db) : IRequestHandler<ListModuleRecordsQuery,PageDto<ModuleRecordDto>>
{
    public async Task<PageDto<ModuleRecordDto>> Handle(ListModuleRecordsQuery request,CancellationToken cancellationToken)
    {
        var module=ModuleCatalog.Get(request.ModuleCode);
        var page=Math.Max(1,request.Page);var size=Math.Clamp(request.PageSize,1,100);
        var query=db.ModuleRecords.AsNoTracking().Where(x=>x.ModuleCode==module.Code&&!x.IsDeleted);
        if(!string.IsNullOrWhiteSpace(request.Search))
        {
            var term=request.Search.Trim();
            query=query.Where(x=>x.Title.Contains(term));
        }
        var total=await query.LongCountAsync(cancellationToken);
        var rows=await query.OrderByDescending(x=>x.CreatedAt).Skip((page-1)*size).Take(size).ToListAsync(cancellationToken);
        return new PageDto<ModuleRecordDto>(rows.Select(CreateModuleRecordHandler.ToDto).ToArray(),page,size,total,page*size<total);
    }
}

public sealed class UpdateModuleRecordHandler(IApplicationDbContext db,ICurrentTenant tenant,IAuditWriter audit) : IRequestHandler<UpdateModuleRecordCommand,ModuleRecordDto>
{
    public async Task<ModuleRecordDto> Handle(UpdateModuleRecordCommand request,CancellationToken cancellationToken)
    {
        var module=ModuleCatalog.Get(request.ModuleCode);
        var entity=await db.ModuleRecords.FirstOrDefaultAsync(x=>x.Id==request.Id&&x.ModuleCode==module.Code&&!x.IsDeleted,cancellationToken)
            ??throw new AppException("not-found","Record was not found in the active tenant scope.",404);
        if(entity.Version!=request.ExpectedVersion) throw new ConcurrencyConflictException("The record changed since it was loaded. Refresh it before retrying.");
        if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Length>240||request.Data.ValueKind!=JsonValueKind.Object)
            throw new AppException("invalid-record","Title and object-shaped data are required.",422);
        if(System.Text.Encoding.UTF8.GetByteCount(request.Data.GetRawText())>1_048_576) throw new AppException("payload-too-large","Record data is limited to 1 MB.",413);
        entity.Title=request.Title.Trim();entity.Data=JsonDocument.Parse(request.Data.GetRawText());entity.Version++;entity.UpdatedAt=DateTimeOffset.UtcNow;
        try{await db.SaveChangesAsync(cancellationToken);}
        catch(DbUpdateConcurrencyException){throw new ConcurrencyConflictException("The record changed concurrently. Refresh it before retrying.");}
        await audit.WriteAsync("module.record.updated",entity.ModuleCode,entity.Id.ToString(),new{entity.Version},cancellationToken);
        return CreateModuleRecordHandler.ToDto(entity);
    }
}

public sealed class DeleteModuleRecordHandler(IApplicationDbContext db,IAuditWriter audit) : IRequestHandler<DeleteModuleRecordCommand>
{
    public async Task Handle(DeleteModuleRecordCommand request,CancellationToken cancellationToken)
    {
        var module=ModuleCatalog.Get(request.ModuleCode);
        var entity=await db.ModuleRecords.FirstOrDefaultAsync(x=>x.Id==request.Id&&x.ModuleCode==module.Code&&!x.IsDeleted,cancellationToken)
            ??throw new AppException("not-found","Record was not found in the active tenant scope.",404);
        if(entity.Version!=request.ExpectedVersion) throw new ConcurrencyConflictException("The record changed since it was loaded.");
        entity.IsDeleted=true;entity.DeletedAt=DateTimeOffset.UtcNow;entity.UpdatedAt=DateTimeOffset.UtcNow;entity.Version++;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync("module.record.archived",entity.ModuleCode,entity.Id.ToString(),new{entity.Version},cancellationToken);
    }
}

public static class ApplicationRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddMediatR(config=>config.RegisterServicesFromAssembly(typeof(ApplicationRegistration).Assembly));
        return services;
    }
}
