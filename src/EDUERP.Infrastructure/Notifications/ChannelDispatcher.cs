using System.Net.Http.Json;
using EDUERP.Application;
using Microsoft.Extensions.Configuration;

namespace EDUERP.Infrastructure.Notifications;

public interface IChannelDispatcher
{
    Task DispatchAsync(string channel,string destination,string subject,string body,CancellationToken cancellationToken);
}

public sealed class ChannelDispatcher(HttpClient httpClient,IEmailSender emailSender,IConfiguration configuration) : IChannelDispatcher
{
    public async Task DispatchAsync(string channel,string destination,string subject,string body,CancellationToken cancellationToken)
    {
        if(channel=="email"){await emailSender.SendAsync(destination,subject,body,cancellationToken);return;}
        var endpoint=configuration[$"Notifications:Channels:{channel}:Endpoint"];
        var key=configuration[$"Notifications:Channels:{channel}:ApiKey"];
        if(string.IsNullOrWhiteSpace(endpoint)||!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||uri.Scheme!="https"||string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException($"Notification provider '{channel}' is not configured with an HTTPS endpoint and API key.");
        using var request=new HttpRequestMessage(HttpMethod.Post,uri);
        request.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",key);
        request.Content=JsonContent.Create(new{to=destination,subject,body,channel});
        using var response=await httpClient.SendAsync(request,cancellationToken);
        if(!response.IsSuccessStatusCode)throw new HttpRequestException($"Notification provider '{channel}' returned HTTP {(int)response.StatusCode}.");
    }
}
