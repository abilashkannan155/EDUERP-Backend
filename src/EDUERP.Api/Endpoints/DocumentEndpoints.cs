using System.Security.Cryptography;
using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Api.Endpoints;

public static class DocumentEndpoints
{
    private const long MaxBytes=25*1024*1024;
    private static readonly Dictionary<string,string> AllowedFiles=new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"]="application/pdf",[ ".png"]="image/png",[".jpg"]="image/jpeg",[".jpeg"]="image/jpeg",
        [".docx"]="application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"]="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    };

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/v1/documents").WithTags("Documents & Signatures");
        group.MapPost("/upload",async(HttpContext context,AppDbContext db,ICurrentTenant tenant,IFileScanner scanner,IDocumentStorage storage,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.TenantId is null||tenant.UserId is null)throw new AppException("tenant-context-required","A verified tenant is required.",401);
            if(!context.Request.HasFormContentType)return Results.BadRequest(new{code="multipart-required"});
            var form=await context.Request.ReadFormAsync(ct);
            var file=form.Files.GetFile("file");
            if(file is null||file.Length<=0||file.Length>MaxBytes)return Results.BadRequest(new{code="file-size-invalid",maxBytes=MaxBytes});
            var extension=Path.GetExtension(Path.GetFileName(file.FileName));
            if(!AllowedFiles.TryGetValue(extension,out var expectedMime)||!string.Equals(file.ContentType,expectedMime,StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new{code="file-type-not-allowed"});
            var buffer=new MemoryStream(checked((int)file.Length));
            await file.CopyToAsync(buffer,ct);buffer.Position=0;
            if(!HasValidSignature(extension,buffer))return Results.BadRequest(new{code="file-signature-invalid"});
            buffer.Position=0;
            var clean=await scanner.IsCleanAsync(buffer,ct);
            if(!clean)return Results.BadRequest(new{code="malware-detected"});
            buffer.Position=0;
            var bytes=buffer.ToArray();
            var hash=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var documentId=Guid.NewGuid();
            var storageKey=$"{tenant.TenantId.Value:N}/{documentId:N}{extension.ToLowerInvariant()}";
            await using(var stream=new MemoryStream(bytes,false))await storage.SaveAsync(storageKey,stream,ct);
            var asset=new DocumentAsset
            {
                Id=documentId,TenantId=tenant.TenantId.Value,BranchId=tenant.BranchId,UploadedBy=tenant.UserId.Value,
                OriginalFileName=Path.GetFileName(file.FileName),StorageKey=storageKey,ContentType=expectedMime,
                Length=bytes.LongLength,Sha256=hash,ScanStatus="Clean",ScannedAt=DateTimeOffset.UtcNow
            };
            db.DocumentAssets.Add(asset);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("document.uploaded","document",asset.Id.ToString(),new{asset.Sha256,asset.Length,asset.ContentType,asset.ScanStatus},ct);
            return Results.Created($"/api/v1/documents/{asset.Id}",new{id=asset.Id,fileName=asset.OriginalFileName,asset.Length,asset.ContentType,asset.Sha256,scanStatus=asset.ScanStatus,asset.CreatedAt});
        }).RequireAuthorization("permission:EDU-024:create").DisableAntiforgery();

        group.MapGet("/{id:guid}/download",async(Guid id,AppDbContext db,IDocumentStorage storage,CancellationToken ct)=>
        {
            var asset=await db.DocumentAssets.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id,ct);
            if(asset is null||asset.ScanStatus!="Clean")return Results.NotFound();
            var stream=await storage.OpenReadAsync(asset.StorageKey,ct);
            return Results.File(stream,asset.ContentType,asset.OriginalFileName,enableRangeProcessing:true);
        }).RequireAuthorization("permission:EDU-024:read");

        group.MapPost("/{id:guid}/sign",async(Guid id,AppDbContext db,ICurrentTenant tenant,IDocumentStorage storage,IDocumentSignatureService signatures,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.UserId is null)throw new AppException("authentication-required","Authentication is required.",401);
            var asset=await db.DocumentAssets.FirstOrDefaultAsync(x=>x.Id==id&&x.ScanStatus=="Clean",ct)
                ??throw new AppException("document-not-found","A clean document was not found in the active tenant scope.",404);
            await using var stream=await storage.OpenReadAsync(asset.StorageKey,ct);
            using var content=new MemoryStream();await stream.CopyToAsync(content,ct);
            if(content.Length>MaxBytes)throw new AppException("document-too-large","Document exceeds the signing size limit.",413);
            var bytes=content.ToArray();
            var (signature,keyId)=signatures.Sign(bytes);
            var item=new DocumentSignature
            {
                TenantId=asset.TenantId,BranchId=asset.BranchId,DocumentAssetId=asset.Id,SignedBy=tenant.UserId.Value,
                SignatureBase64=signature,ContentHash=asset.Sha256,KeyId=keyId
            };
            db.DocumentSignatures.Add(item);await db.SaveChangesAsync(ct);
            await audit.WriteAsync("document.signed","document-signature",item.Id.ToString(),new{item.DocumentAssetId,item.ContentHash,item.KeyId},ct);
            return Results.Ok(new{id=item.Id,documentId=id,item.ContentHash,item.Algorithm,item.KeyId,signedAt=item.CreatedAt});
        }).RequireAuthorization("permission:EDU-024:update");

        group.MapGet("/{id:guid}/verify",async(Guid id,AppDbContext db,IDocumentStorage storage,IDocumentSignatureService signatures,CancellationToken ct)=>
        {
            var asset=await db.DocumentAssets.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.ScanStatus=="Clean",ct);
            if(asset is null)return Results.NotFound();
            var items=await db.DocumentSignatures.AsNoTracking().Where(x=>x.DocumentAssetId==id).OrderByDescending(x=>x.CreatedAt).ToListAsync(ct);
            if(items.Count==0)return Results.Ok(new{verified=false,reason="no-signature"});
            await using var stream=await storage.OpenReadAsync(asset.StorageKey,ct);
            using var content=new MemoryStream();await stream.CopyToAsync(content,ct);
            var bytes=content.ToArray();
            var latest=items[0];
            var hash=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var contentMatches=CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(hash),System.Text.Encoding.ASCII.GetBytes(latest.ContentHash));
            var signatureValid=contentMatches&&signatures.Verify(bytes,latest.SignatureBase64,latest.KeyId);
            return Results.Ok(new{verified=signatureValid,contentMatches,signatureValid,latest.KeyId,latest.CreatedAt});
        }).RequireAuthorization("permission:EDU-024:read");
        return endpoints;
    }

    private static bool HasValidSignature(string extension,MemoryStream stream)
    {
        Span<byte> header=stackalloc byte[8];stream.Position=0;var read=stream.Read(header);stream.Position=0;
        return extension.ToLowerInvariant() switch
        {
            ".pdf"=>read>=5&&header[..5].SequenceEqual("%PDF-"u8),
            ".png"=>read==8&&header.SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),
            ".jpg" or ".jpeg"=>read>=3&&header[0]==0xff&&header[1]==0xd8&&header[2]==0xff,
            ".docx" or ".xlsx"=>read>=4&&header[0]==0x50&&header[1]==0x4b&&header[2] is 0x03 or 0x05 or 0x07&&header[3] is 0x04 or 0x06 or 0x08,
            _=>false
        };
    }
}
