using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options,ICurrentTenant currentTenant)
    : IdentityDbContext<AppUser,IdentityRole<Guid>,Guid>(options),IApplicationDbContext
{
    public DbSet<Tenant> Tenants=>Set<Tenant>();
    public DbSet<Branch> Branches=>Set<Branch>();
    public DbSet<TenantMembership> TenantMemberships=>Set<TenantMembership>();
    public DbSet<RolePermission> RolePermissions=>Set<RolePermission>();
    public DbSet<ModuleRecord> ModuleRecords=>Set<ModuleRecord>();
    public DbSet<IdempotencyRecord> IdempotencyRecords=>Set<IdempotencyRecord>();
    public DbSet<RefreshToken> RefreshTokens=>Set<RefreshToken>();
    public DbSet<ApprovalRequest> ApprovalRequests=>Set<ApprovalRequest>();
    public DbSet<ApprovalDecision> ApprovalDecisions=>Set<ApprovalDecision>();
    public DbSet<AuditEvent> AuditEvents=>Set<AuditEvent>();
    public DbSet<OutboxMessage> OutboxMessages=>Set<OutboxMessage>();
    public DbSet<DocumentAsset> DocumentAssets=>Set<DocumentAsset>();
    public DbSet<DocumentSignature> DocumentSignatures=>Set<DocumentSignature>();
    public DbSet<PaymentIntent> PaymentIntents=>Set<PaymentIntent>();
    public DbSet<PaymentRefund> PaymentRefunds=>Set<PaymentRefund>();
    public DbSet<StatutoryPayrollPolicy> PayrollPolicies=>Set<StatutoryPayrollPolicy>();
    public DbSet<BackupJob> BackupJobs=>Set<BackupJob>();
    public DbSet<ReportSchedule> ReportSchedules=>Set<ReportSchedule>();
    public DbSet<ReportRun> ReportRuns=>Set<ReportRun>();
    public DbSet<WebhookReceipt> WebhookReceipts=>Set<WebhookReceipt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<AppUser>().Property(x=>x.DisplayName).HasMaxLength(180).IsRequired();
        modelBuilder.Entity<Tenant>(b=>
        {
            b.ToTable("tenants");b.HasKey(x=>x.Id);b.Property(x=>x.Name).HasMaxLength(180).IsRequired();
            b.Property(x=>x.Slug).HasMaxLength(90).IsRequired();b.HasIndex(x=>x.Slug).IsUnique();
        });
        modelBuilder.Entity<Branch>(b=>
        {
            b.ToTable("branches");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.Code}).IsUnique();
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<TenantMembership>(b=>
        {
            b.ToTable("tenant_memberships");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.UserId,x.BranchId}).IsUnique();
            b.HasIndex(x=>new{x.UserId,x.IsActive});
        });
        modelBuilder.Entity<RolePermission>(b=>
        {
            b.ToTable("role_permissions");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.RoleCode,x.ModuleCode,x.Action}).IsUnique();
            b.Property(x=>x.RoleCode).HasMaxLength(80);b.Property(x=>x.ModuleCode).HasMaxLength(20);b.Property(x=>x.Action).HasMaxLength(30);
        });
        modelBuilder.Entity<ModuleRecord>(b=>
        {
            b.ToTable("module_records");b.HasKey(x=>x.Id);b.Property(x=>x.ModuleCode).HasMaxLength(20).IsRequired();
            b.Property(x=>x.Title).HasMaxLength(240).IsRequired();b.Property(x=>x.Data).HasColumnType("jsonb");
            b.Property(x=>x.Version).IsConcurrencyToken();b.HasIndex(x=>new{x.TenantId,x.ModuleCode,x.CreatedAt});
            b.HasQueryFilter(x=>!x.IsDeleted&&(currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId&&(currentTenant.BranchId==null||x.BranchId==null||x.BranchId==currentTenant.BranchId))));
        });
        modelBuilder.Entity<IdempotencyRecord>(b=>
        {
            b.ToTable("idempotency_records");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.ModuleCode,x.Key}).IsUnique();
            b.Property(x=>x.Key).HasMaxLength(120);b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId&&(currentTenant.BranchId==null||x.BranchId==null||x.BranchId==currentTenant.BranchId)));
        });
        modelBuilder.Entity<RefreshToken>(b=>
        {
            b.ToTable("refresh_tokens");b.HasKey(x=>x.Id);b.HasIndex(x=>x.TokenHash).IsUnique();b.Property(x=>x.TokenHash).HasMaxLength(64);
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<ApprovalRequest>(b=>
        {
            b.ToTable("approval_requests");b.HasKey(x=>x.Id);b.Property(x=>x.Reference).HasMaxLength(50);b.Property(x=>x.Version).IsConcurrencyToken();
            b.HasIndex(x=>new{x.TenantId,x.Reference}).IsUnique();
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId&&(currentTenant.BranchId==null||x.BranchId==null||x.BranchId==currentTenant.BranchId)));
        });
        modelBuilder.Entity<ApprovalDecision>(b=>
        {
            b.ToTable("approval_decisions");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.ApprovalRequestId,x.CreatedAt});
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<AuditEvent>(b=>
        {
            b.ToTable("audit_events");b.HasKey(x=>x.Id);b.Property(x=>x.EntryHash).HasMaxLength(64);b.Property(x=>x.PreviousHash).HasMaxLength(64);
            b.HasIndex(x=>new{x.TenantId,x.CreatedAt});
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId&&(currentTenant.BranchId==null||x.BranchId==null||x.BranchId==currentTenant.BranchId)));
        });
        modelBuilder.Entity<OutboxMessage>(b=>
        {
            b.ToTable("outbox_messages");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.Status,x.NextAttemptAt});
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<DocumentAsset>(b=>
        {
            b.ToTable("document_assets");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.Sha256});
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId&&(currentTenant.BranchId==null||x.BranchId==null||x.BranchId==currentTenant.BranchId)));
        });
        modelBuilder.Entity<DocumentSignature>(b=>
        {
            b.ToTable("document_signatures");b.HasKey(x=>x.Id);
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<PaymentIntent>(b=>
        {
            b.ToTable("payment_intents");b.HasKey(x=>x.Id);b.Property(x=>x.Version).IsConcurrencyToken();
            b.HasIndex(x=>new{x.TenantId,x.Reference}).IsUnique();
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId&&(currentTenant.BranchId==null||x.BranchId==null||x.BranchId==currentTenant.BranchId)));
        });
        modelBuilder.Entity<PaymentRefund>(b=>
        {
            b.ToTable("payment_refunds");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.PaymentIntentId,x.IdempotencyKey}).IsUnique();
            b.HasIndex(x=>x.ProviderRefundId);
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<StatutoryPayrollPolicy>(b=>
        {
            b.ToTable("statutory_payroll_policies");b.HasKey(x=>x.Id);b.Property(x=>x.RulesJson).HasColumnType("jsonb");
            b.HasIndex(x=>new{x.TenantId,x.Jurisdiction,x.PolicyVersion}).IsUnique();
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<BackupJob>(b=>
        {
            b.ToTable("backup_jobs");b.HasKey(x=>x.Id);
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<ReportSchedule>(b=>
        {
            b.ToTable("report_schedules");b.HasKey(x=>x.Id);b.Property(x=>x.DefinitionJson).HasColumnType("jsonb");
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<ReportRun>(b=>
        {
            b.ToTable("report_runs");b.HasKey(x=>x.Id);
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
        modelBuilder.Entity<WebhookReceipt>(b=>
        {
            b.ToTable("webhook_receipts");b.HasKey(x=>x.Id);b.HasIndex(x=>new{x.TenantId,x.Provider,x.EventId}).IsUnique();
            b.HasQueryFilter(x=>currentTenant.IsPlatformAdmin||(currentTenant.TenantId!=null&&x.TenantId==currentTenant.TenantId));
        });
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken=default)
    {
        foreach(var entry in ChangeTracker.Entries<TenantEntity>())
        {
            if(entry.State==EntityState.Added)
            {
                if(!currentTenant.IsPlatformAdmin&&(currentTenant.TenantId is null||entry.Entity.TenantId!=currentTenant.TenantId))
                    throw new InvalidOperationException("Tenant-scoped writes require a matching authenticated tenant context.");
                if(entry.Entity.TenantId==Guid.Empty&&currentTenant.TenantId is not null)entry.Entity.TenantId=currentTenant.TenantId.Value;
                if(entry.Entity.TenantId==Guid.Empty)throw new InvalidOperationException("Tenant-scoped entities require a tenant id.");
            }
            if(entry.State==EntityState.Modified)entry.Entity.UpdatedAt=DateTimeOffset.UtcNow;
        }
        foreach(var entry in ChangeTracker.Entries<AuditEvent>())
            if(entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Audit events are append-only.");
        return await base.SaveChangesAsync(cancellationToken);
    }
}
