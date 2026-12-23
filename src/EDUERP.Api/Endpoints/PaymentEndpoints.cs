using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Payments;
using EDUERP.Infrastructure.Persistence;
using EDUERP.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EDUERP.Api.Endpoints;

public sealed record CreatePaymentOrderRequest(string Reference,long AmountMinor,string Currency,string Purpose);
public sealed record CreateRefundRequest(long AmountMinor,string Reason);

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/v1/payments").WithTags("Payments & Refunds");
        group.MapPost("/orders",async(CreatePaymentOrderRequest request,AppDbContext db,ICurrentTenant tenant,IPaymentGateway gateway,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.TenantId is null||tenant.UserId is null)throw new AppException("tenant-context-required","A verified tenant is required.",401);
            if(string.IsNullOrWhiteSpace(request.Reference)||request.Reference.Length>100||request.AmountMinor<=0||!request.Currency.Equals("INR",StringComparison.OrdinalIgnoreCase))
                throw new AppException("payment-invalid","A unique reference, positive amount and INR currency are required.",422);
            var existing=await db.PaymentIntents.FirstOrDefaultAsync(x=>x.Reference==request.Reference,ct);
            if(existing is not null)
            {
                if(existing.AmountMinor!=request.AmountMinor||!existing.Currency.Equals(request.Currency,StringComparison.OrdinalIgnoreCase))
                    throw new AppException("payment-reference-conflict","The payment reference already exists with different details.",409);
                return Results.Ok(new{id=existing.Id,reference=existing.Reference,orderId=existing.ProviderOrderId,status=existing.Status,amountMinor=existing.AmountMinor,currency=existing.Currency});
            }
            var intent=new PaymentIntent
            {
                TenantId=tenant.TenantId.Value,BranchId=tenant.BranchId,Reference=request.Reference.Trim(),
                AmountMinor=request.AmountMinor,Currency=request.Currency.ToUpperInvariant(),Purpose=request.Purpose.Trim(),
                CreatedBy=tenant.UserId.Value,Status="Initiating"
            };
            db.PaymentIntents.Add(intent);await db.SaveChangesAsync(ct);
            try
            {
                var order=await gateway.CreateOrderAsync(intent.AmountMinor,intent.Currency,intent.Reference,ct);
                intent.ProviderOrderId=order.ProviderOrderId;intent.Status="AwaitingPayment";intent.Version++;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("payment.order.created","payment-intent",intent.Id.ToString(),new{intent.AmountMinor,intent.Currency,intent.ProviderOrderId},ct);
                return Results.Created($"/api/v1/payments/{intent.Id}",new{id=intent.Id,reference=intent.Reference,orderId=order.ProviderOrderId,publicKey=order.PublicKey,amountMinor=order.AmountMinor,currency=order.Currency,status=intent.Status});
            }
            catch
            {
                intent.Status="ProviderError";intent.Version++;
                await db.SaveChangesAsync(ct);
                throw;
            }
        }).RequireAuthorization("permission:EDU-019:create");

        group.MapPost("/{id:guid}/refunds",async(Guid id,CreateRefundRequest request,HttpContext context,AppDbContext db,ICurrentTenant tenant,IPaymentGateway gateway,IAuditWriter audit,CancellationToken ct)=>
        {
            if(tenant.UserId is null)throw new AppException("authentication-required","Authentication is required.",401);
            var key=context.Request.Headers["Idempotency-Key"].FirstOrDefault();
            if(string.IsNullOrWhiteSpace(key)||key.Length>120)throw new AppException("idempotency-key-required","A valid Idempotency-Key header is required for refunds.",422);
            if(request.AmountMinor<=0)throw new AppException("refund-amount-invalid","Refund amount must be positive.",422);
            var payment=await db.PaymentIntents.FirstOrDefaultAsync(x=>x.Id==id,ct)
                ??throw new AppException("payment-not-found","Payment intent was not found in the active tenant scope.",404);
            var prior=await db.PaymentRefunds.FirstOrDefaultAsync(x=>x.PaymentIntentId==id&&x.IdempotencyKey==key,ct);
            if(prior is not null)return Results.Ok(new{id=prior.Id,status=prior.Status,providerRefundId=prior.ProviderRefundId});
            if(payment.Status!="Captured"||string.IsNullOrWhiteSpace(payment.ProviderPaymentId))
                throw new AppException("payment-not-captured","Only captured payments can be refunded.",409);
            var pending=await db.PaymentRefunds.Where(x=>x.PaymentIntentId==id&&x.Status!="Failed"&&x.Status!="Cancelled").SumAsync(x=>(long?)x.AmountMinor,ct)??0;
            if(request.AmountMinor>payment.AmountMinor-payment.RefundedAmountMinor-pending)
                throw new AppException("refund-exceeds-captured","Refund total cannot exceed the captured amount.",422);
            var refund=new PaymentRefund{TenantId=payment.TenantId,BranchId=payment.BranchId,PaymentIntentId=id,IdempotencyKey=key,AmountMinor=request.AmountMinor,Reason=request.Reason.Trim(),Status="Initiating",CreatedBy=tenant.UserId.Value};
            db.PaymentRefunds.Add(refund);await db.SaveChangesAsync(ct);
            try
            {
                var providerId=await gateway.RefundAsync(payment.ProviderPaymentId,request.AmountMinor,ct);
                refund.ProviderRefundId=providerId;refund.Status="PendingProviderConfirmation";
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("payment.refund.requested","payment-refund",refund.Id.ToString(),new{refund.AmountMinor,refund.ProviderRefundId},ct);
                return Results.Accepted($"/api/v1/payments/refunds/{refund.Id}",new{id=refund.Id,status=refund.Status,providerRefundId=providerId});
            }
            catch
            {
                refund.Status="Failed";await db.SaveChangesAsync(ct);throw;
            }
        }).RequireAuthorization("permission:EDU-019:approve");

        group.MapPost("/webhooks/razorpay",async(HttpContext context,AppDbContext db,IPaymentGateway gateway,ITenantScopeSetter tenantScope,IAuditWriter audit,CancellationToken ct)=>
        {
            using var reader=new StreamReader(context.Request.Body,Encoding.UTF8);
            var payload=await reader.ReadToEndAsync(ct);
            var signature=context.Request.Headers["X-Razorpay-Signature"].FirstOrDefault()??"";
            if(!gateway.VerifyWebhook(payload,signature))return Results.Unauthorized();
            using var document=JsonDocument.Parse(payload);
            var root=document.RootElement;
            var eventName=root.TryGetProperty("event",out var eventElement)?eventElement.GetString()??"": "";
            var eventId=context.Request.Headers["X-Razorpay-Event-Id"].FirstOrDefault()
                ??Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
            string? orderId=null;string? paymentId=null;string? refundId=null;long? amountRefunded=null;
            JsonElement entity=default;
            if(eventName.StartsWith("refund.",StringComparison.Ordinal))
            {
                entity=root.GetProperty("payload").GetProperty("refund").GetProperty("entity");
                paymentId=entity.TryGetProperty("payment_id",out var pay)?pay.GetString():null;
                refundId=entity.TryGetProperty("id",out var refId)?refId.GetString():null;
            }
            else
            {
                entity=root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
                orderId=entity.TryGetProperty("order_id",out var order)?order.GetString():null;
                paymentId=entity.TryGetProperty("id",out var payment)?payment.GetString():null;
            }
            using var systemScope=tenantScope.BeginScope(null,null,null,true);
            var intent=orderId is not null
                ?await db.PaymentIntents.IgnoreQueryFilters().FirstOrDefaultAsync(x=>x.ProviderOrderId==orderId,ct)
                :paymentId is not null?await db.PaymentIntents.IgnoreQueryFilters().FirstOrDefaultAsync(x=>x.ProviderPaymentId==paymentId,ct):null;
            if(intent is null)return Results.NotFound(new{code="payment-intent-not-found"});
            if(await db.WebhookReceipts.IgnoreQueryFilters().AnyAsync(x=>x.TenantId==intent.TenantId&&x.Provider=="razorpay"&&x.EventId==eventId,ct))
                return Results.Ok(new{received=true,duplicate=true});
            var receipt=new WebhookReceipt{TenantId=intent.TenantId,BranchId=intent.BranchId,Provider="razorpay",EventId=eventId,Status="Processed"};
            db.WebhookReceipts.Add(receipt);
            if(eventName=="payment.captured")
            {
                intent.ProviderPaymentId=paymentId;intent.Status="Captured";intent.Version++;
            }
            else if(eventName=="payment.failed")
            {
                intent.ProviderPaymentId=paymentId;intent.Status="Failed";intent.Version++;
            }
            else if(eventName=="refund.processed"&&refundId is not null)
            {
                var refund=await db.PaymentRefunds.IgnoreQueryFilters().FirstOrDefaultAsync(x=>x.ProviderRefundId==refundId&&x.TenantId==intent.TenantId,ct);
                if(refund is not null&&refund.Status!="Processed")
                {
                    refund.Status="Processed";intent.RefundedAmountMinor+=refund.AmountMinor;
                    intent.Status=intent.RefundedAmountMinor>=intent.AmountMinor?"Refunded":"PartiallyRefunded";
                    intent.Version++;
                }
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("payment.webhook.processed","payment-intent",intent.Id.ToString(),new{eventName,eventId,intent.Status},ct);
            return Results.Ok(new{received=true,status=intent.Status});
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapGet("/{id:guid}",async(Guid id,AppDbContext db,CancellationToken ct)=>
        {
            var item=await db.PaymentIntents.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id,ct);
            return item is null?Results.NotFound():Results.Ok(new{id=item.Id,item.Reference,item.AmountMinor,item.Currency,item.Status,item.RefundedAmountMinor,item.CreatedAt});
        }).RequireAuthorization("permission:EDU-019:read");
        return endpoints;
    }
}
