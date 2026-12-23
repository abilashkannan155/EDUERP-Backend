using System.Text.Json;

namespace EDUERP.Domain;

public abstract class TenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Branch : TenantEntity
{
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class TenantMembership : TenantEntity
{
    public Guid UserId { get; set; }
    public string RoleCode { get; set; } = "InstitutionAdmin";
    public bool IsActive { get; set; } = true;
}

public sealed class RolePermission
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string RoleCode { get; set; } = "";
    public string ModuleCode { get; set; } = "";
    public string Action { get; set; } = "";
}

public sealed class ModuleRecord : TenantEntity
{
    public string ModuleCode { get; set; } = "";
    public string Title { get; set; } = "";
    public JsonDocument Data { get; set; } = JsonDocument.Parse("{}");
    public int Version { get; set; } = 1;
    public Guid CreatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class IdempotencyRecord : TenantEntity
{
    public string ModuleCode { get; set; } = "";
    public string Key { get; set; } = "";
    public Guid RecordId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class RefreshToken : TenantEntity
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }
    public string CreatedByIp { get; set; } = "";
}

public sealed class ApprovalRequest : TenantEntity
{
    public string Reference { get; set; } = "";
    public string ModuleCode { get; set; } = "";
    public Guid ResourceId { get; set; }
    public Guid RequestedBy { get; set; }
    public string RequestedForRole { get; set; } = "";
    public string State { get; set; } = "Pending";
    public string Summary { get; set; } = "";
    public int Version { get; set; } = 1;
    public DateTimeOffset? DecidedAt { get; set; }
}

public sealed class ApprovalDecision : TenantEntity
{
    public Guid ApprovalRequestId { get; set; }
    public Guid DecidedBy { get; set; }
    public string Decision { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class AuditEvent : TenantEntity
{
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string ResourceType { get; set; } = "";
    public string ResourceId { get; set; } = "";
    public string Outcome { get; set; } = "Success";
    public string CorrelationId { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public string PreviousHash { get; set; } = "";
    public string EntryHash { get; set; } = "";
}

public sealed class OutboxMessage : TenantEntity
{
    public string Channel { get; set; } = "";
    public string Destination { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public string? LastError { get; set; }
}

public sealed class DocumentAsset : TenantEntity
{
    public Guid UploadedBy { get; set; }
    public string OriginalFileName { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Length { get; set; }
    public string Sha256 { get; set; } = "";
    public string ScanStatus { get; set; } = "Pending";
    public DateTimeOffset? ScannedAt { get; set; }
}

public sealed class DocumentSignature : TenantEntity
{
    public Guid DocumentAssetId { get; set; }
    public Guid SignedBy { get; set; }
    public string Algorithm { get; set; } = "RSA-SHA256";
    public string SignatureBase64 { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public string KeyId { get; set; } = "";
}

public sealed class PaymentIntent : TenantEntity
{
    public string Reference { get; set; } = "";
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "INR";
    public string Provider { get; set; } = "razorpay";
    public string? ProviderOrderId { get; set; }
    public string Status { get; set; } = "Created";
    public string Purpose { get; set; } = "Fee";
    public Guid CreatedBy { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class StatutoryPayrollPolicy : TenantEntity
{
    public string Name { get; set; } = "";
    public string Jurisdiction { get; set; } = "IN";
    public string PolicyVersion { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public string RulesJson { get; set; } = "{}";
    public bool IsActive { get; set; }
}

public sealed class BackupJob : TenantEntity
{
    public string Status { get; set; } = "Queued";
    public string BackupKey { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public Guid RequestedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? FailureCode { get; set; }
}
