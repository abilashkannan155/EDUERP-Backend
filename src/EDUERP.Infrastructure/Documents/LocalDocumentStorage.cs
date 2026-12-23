using EDUERP.Application;
using Microsoft.Extensions.Configuration;

namespace EDUERP.Infrastructure.Documents;

public sealed class LocalDocumentStorage(IConfiguration configuration) : IDocumentStorage
{
    private string Root=>Path.GetFullPath(configuration["Storage:LocalPath"]??"./storage/documents");
    private string Resolve(string key)
    {
        if(string.IsNullOrWhiteSpace(key)||key.Contains("..",StringComparison.Ordinal)||Path.IsPathRooted(key))
            throw new InvalidOperationException("Invalid document storage key.");
        var path=Path.GetFullPath(Path.Combine(Root,key.Replace('/',Path.DirectorySeparatorChar)));
        if(!path.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.Ordinal))throw new InvalidOperationException("Document key escapes storage root.");
        return path;
    }
    public async Task<string> SaveAsync(string key,Stream content,CancellationToken cancellationToken)
    {
        var path=Resolve(key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,FileOptions.Asynchronous|FileOptions.WriteThrough);
        await content.CopyToAsync(output,cancellationToken);return key;
    }
    public Task<Stream> OpenReadAsync(string key,CancellationToken cancellationToken)
    {
        Stream stream=new FileStream(Resolve(key),FileMode.Open,FileAccess.Read,FileShare.Read,81920,FileOptions.Asynchronous|FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }
    public Task DeleteAsync(string key,CancellationToken cancellationToken){var path=Resolve(key);if(File.Exists(path))File.Delete(path);return Task.CompletedTask;}
}
