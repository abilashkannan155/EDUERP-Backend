using System.Security.Cryptography;
using EDUERP.Application;
using Microsoft.Extensions.Configuration;

namespace EDUERP.Infrastructure.Documents;

public sealed class RsaDocumentSignatureService(IConfiguration configuration) : IDocumentSignatureService
{
    public (string Signature,string KeyId) Sign(ReadOnlySpan<byte> content)
    {
        var pem=configuration["Signing:PrivateKeyPem"];
        var keyId=configuration["Signing:KeyId"];
        if(string.IsNullOrWhiteSpace(pem)||string.IsNullOrWhiteSpace(keyId))
            throw new AppException("document-signing-not-configured","Document signing key is not configured.",503);
        using var rsa=RSA.Create();rsa.ImportFromPem(pem);
        return(Convert.ToBase64String(rsa.SignData(content,HashAlgorithmName.SHA256,RSASignaturePadding.Pss)),keyId);
    }

    public bool Verify(ReadOnlySpan<byte> content,string signature,string keyId)
    {
        if(!string.Equals(configuration["Signing:KeyId"],keyId,StringComparison.Ordinal))return false;
        var pem=configuration["Signing:PublicKeyPem"];
        if(string.IsNullOrWhiteSpace(pem))return false;
        try
        {
            using var rsa=RSA.Create();rsa.ImportFromPem(pem);
            return rsa.VerifyData(content,Convert.FromBase64String(signature),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        }
        catch(FormatException){return false;}
        catch(CryptographicException){return false;}
    }
}
