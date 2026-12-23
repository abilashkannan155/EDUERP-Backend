using System.Net;
using System.Net.Mail;
using EDUERP.Application;
using Microsoft.Extensions.Configuration;

namespace EDUERP.Infrastructure.Identity;

public sealed class SmtpEmailSender(IConfiguration configuration) : IEmailSender
{
    public async Task SendAsync(string destination,string subject,string body,CancellationToken cancellationToken)
    {
        var host=configuration["Notifications:Email:SmtpHost"];
        var from=configuration["Notifications:Email:From"];
        if(string.IsNullOrWhiteSpace(host)||string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("Email provider is not configured. Set Notifications:Email:SmtpHost and From.");
        var port=int.TryParse(configuration["Notifications:Email:Port"],out var parsed)?parsed:587;
        using var client=new SmtpClient(host,port)
        {
            EnableSsl=!string.Equals(configuration["Notifications:Email:EnableSsl"],"false",StringComparison.OrdinalIgnoreCase),
            DeliveryMethod=SmtpDeliveryMethod.Network
        };
        var username=configuration["Notifications:Email:Username"];
        var password=configuration["Notifications:Email:Password"];
        if(!string.IsNullOrWhiteSpace(username))client.Credentials=new NetworkCredential(username,password);
        using var message=new MailMessage(from,destination,subject,body){IsBodyHtml=false};
        await client.SendMailAsync(message,cancellationToken);
    }
}
