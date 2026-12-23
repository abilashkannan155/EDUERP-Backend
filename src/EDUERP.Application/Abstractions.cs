using EDUERP.Domain;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Application;

public interface ICurrentTenant
{
    Guid? TenantId { get; }
    Guid? BranchId { get; }
    Guid? UserId { get; }
    bool IsPlatformAdmin { get; }
}

public interface ITenantScopeSetter
{
    IDisposable BeginScope(Guid? tenantId,Guid? branchId,Guid? userId,bool isPlatformAdmin=false);
}

public interface IApplicationDbContext
{
    DbSet<ModuleRecord> ModuleRecords { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<ApprovalRequest> ApprovalRequests { get; }
    DbSet<ApprovalDecision> ApprovalDecisions { get; }
    DbSet<AuditEvent> AuditEvents { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    DbSet<DocumentAsset> DocumentAssets { get; }
    DbSet<DocumentSignature> DocumentSignatures { get; }
    DbSet<PaymentIntent> PaymentIntents { get; }
    DbSet<StatutoryPayrollPolicy> PayrollPolicies { get; }
    DbSet<BackupJob> BackupJobs { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken=default);
}

public interface IAuditWriter
{
    Task WriteAsync(string action,string resourceType,string resourceId,object? payload,CancellationToken cancellationToken);
}

public interface IPermissionService
{
    Task<bool> IsAllowedAsync(Guid userId,Guid tenantId,string roleCode,string moduleCode,string action,CancellationToken cancellationToken);
}

public interface IEmailSender
{
    Task SendAsync(string destination,string subject,string body,CancellationToken cancellationToken);
}

public sealed record PaymentOrder(string ProviderOrderId,string Currency,long AmountMinor,string PublicKey);
public interface IPaymentGateway
{
    Task<PaymentOrder> CreateOrderAsync(long amountMinor,string currency,string receipt,CancellationToken cancellationToken);
    Task<string> RefundAsync(string providerPaymentId,long amountMinor,CancellationToken cancellationToken);
    bool VerifyWebhook(string payload,string signature);
}

public interface IDocumentStorage
{
    Task<string> SaveAsync(string key,Stream content,CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string key,CancellationToken cancellationToken);
    Task DeleteAsync(string key,CancellationToken cancellationToken);
}

public interface IFileScanner
{
    Task<bool> IsCleanAsync(Stream content,CancellationToken cancellationToken);
}

public interface IDocumentSignatureService
{
    (string Signature,string KeyId) Sign(ReadOnlySpan<byte> content);
    bool Verify(ReadOnlySpan<byte> content,string signature,string keyId);
}
