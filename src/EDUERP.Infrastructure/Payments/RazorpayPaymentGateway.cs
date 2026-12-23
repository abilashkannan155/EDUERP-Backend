using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EDUERP.Application;
using Microsoft.Extensions.Configuration;

namespace EDUERP.Infrastructure.Payments;

public sealed class RazorpayPaymentGateway(HttpClient httpClient,IConfiguration configuration) : IPaymentGateway
{
    private string KeyId=>configuration["Payments:Razorpay:KeyId"]??"";
    private string Secret=>configuration["Payments:Razorpay:KeySecret"]??"";
    private string WebhookSecret=>configuration["Payments:Razorpay:WebhookSecret"]??"";
    private void EnsureConfigured()
    {
        if(string.IsNullOrWhiteSpace(KeyId)||string.IsNullOrWhiteSpace(Secret))
            throw new AppException("payment-provider-not-configured","Razorpay credentials are not configured in this environment.",503);
    }

    public async Task<PaymentOrder> CreateOrderAsync(long amountMinor,string currency,string receipt,CancellationToken cancellationToken)
    {
        EnsureConfigured();
        if(amountMinor<=0||amountMinor>100_000_000_00L)throw new AppException("invalid-payment-amount","Payment amount is outside the accepted range.",422);
        using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.razorpay.com/v1/orders");
        request.Headers.Authorization=new AuthenticationHeaderValue("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes($"{KeyId}:{Secret}")));
        request.Content=JsonContent.Create(new{amount=amountMinor,currency=currency.ToUpperInvariant(),receipt, payment_capture=1});
        using var response=await httpClient.SendAsync(request,cancellationToken);
        if(!response.IsSuccessStatusCode)throw new AppException("payment-provider-error","Payment provider did not create an order.",503);
        using var document=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root=document.RootElement;
        return new PaymentOrder(root.GetProperty("id").GetString()??throw new InvalidOperationException("Provider order id missing."),root.GetProperty("currency").GetString()??currency,root.GetProperty("amount").GetInt64(),KeyId);
    }

    public async Task<string> RefundAsync(string providerPaymentId,long amountMinor,CancellationToken cancellationToken)
    {
        EnsureConfigured();
        if(string.IsNullOrWhiteSpace(providerPaymentId)||amountMinor<=0)throw new AppException("invalid-refund","Payment reference and positive refund amount are required.",422);
        using var request=new HttpRequestMessage(HttpMethod.Post,$"https://api.razorpay.com/v1/payments/{Uri.EscapeDataString(providerPaymentId)}/refund");
        request.Headers.Authorization=new AuthenticationHeaderValue("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes($"{KeyId}:{Secret}")));
        request.Content=JsonContent.Create(new{amount=amountMinor});
        using var response=await httpClient.SendAsync(request,cancellationToken);
        if(!response.IsSuccessStatusCode)throw new AppException("refund-provider-error","Payment provider did not accept the refund.",503);
        using var document=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.GetProperty("id").GetString()??throw new InvalidOperationException("Provider refund id missing.");
    }

    public bool VerifyWebhook(string payload,string signature)
    {
        if(string.IsNullOrWhiteSpace(WebhookSecret)||string.IsNullOrWhiteSpace(signature))return false;
        var expected=HMACSHA256.HashData(Encoding.UTF8.GetBytes(WebhookSecret),Encoding.UTF8.GetBytes(payload));
        byte[] supplied;
        try{supplied=Convert.FromHexString(signature);}catch(FormatException){return false;}
        return expected.Length==supplied.Length&&CryptographicOperations.FixedTimeEquals(expected,supplied);
    }
}
