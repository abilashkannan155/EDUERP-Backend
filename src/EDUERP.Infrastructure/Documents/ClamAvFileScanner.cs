using System.Buffers.Binary;
using System.Net.Sockets;
using EDUERP.Application;
using Microsoft.Extensions.Configuration;

namespace EDUERP.Infrastructure.Documents;

public sealed class ClamAvFileScanner(IConfiguration configuration) : IFileScanner
{
    public async Task<bool> IsCleanAsync(Stream content,CancellationToken cancellationToken)
    {
        var host=configuration["Security:ClamAv:Host"];
        if(string.IsNullOrWhiteSpace(host)||!int.TryParse(configuration["Security:ClamAv:Port"],out var port))
            throw new AppException("malware-scanner-not-configured","Document upload is disabled until the ClamAV scanner is configured.",503);
        using var client=new TcpClient();
        await client.ConnectAsync(host,port,cancellationToken);
        await using var network=client.GetStream();
        var command=System.Text.Encoding.ASCII.GetBytes("zINSTREAM\0");
        await network.WriteAsync(command,cancellationToken);
        var buffer=new byte[64*1024];
        int read;
        while((read=await content.ReadAsync(buffer,cancellationToken))>0)
        {
            var length=new byte[4];BinaryPrimitives.WriteInt32BigEndian(length,read);
            await network.WriteAsync(length,cancellationToken);await network.WriteAsync(buffer.AsMemory(0,read),cancellationToken);
        }
        await network.WriteAsync(new byte[4],cancellationToken);await network.FlushAsync(cancellationToken);
        using var reader=new StreamReader(network,System.Text.Encoding.UTF8,leaveOpen:true);
        var response=await reader.ReadLineAsync(cancellationToken);
        if(response is null)throw new AppException("malware-scanner-unavailable","ClamAV returned no scan result.",503);
        if(response.EndsWith(" OK",StringComparison.Ordinal))return true;
        if(response.Contains("FOUND",StringComparison.Ordinal))return false;
        throw new AppException("malware-scan-failed","ClamAV could not establish a clean scan result.",503);
    }
}
