namespace EDUERP.Domain;

public sealed class PaymentRefund : TenantEntity
{
    public Guid PaymentIntentId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public long AmountMinor { get; set; }
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Initiating";
    public string? ProviderRefundId { get; set; }
    public Guid CreatedBy { get; set; }
}
