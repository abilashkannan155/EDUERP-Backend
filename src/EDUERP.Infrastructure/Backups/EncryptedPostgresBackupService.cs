using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using EDUERP.Application;
using EDUERP.Domain;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace EDUERP.Infrastructure.Backups;

public sealed record BackupArtifact(string StorageKey,string Sha256,long SizeBytes);
public interface IEncryptedBackupService
{
    Task<BackupArtifact> CreateAsync(Guid jobId,CancellationToken cancellationToken);
    Task RestoreIsolatedAsync(BackupJob job,string confirmation,CancellationToken cancellationToken);
}

public sealed class EncryptedPostgresBackupService(IConfiguration configuration) : IEncryptedBackupService
{
    private static readonly byte[] Magic="EDUERPBAK1"u8.ToArray();
    private const int NonceSize=12;
    private const int TagSize=16;

    public async Task<BackupArtifact> CreateAsync(Guid jobId,CancellationToken cancellationToken)
    {
        var connection=configuration["Backup:SourceConnectionString"];
        if(string.IsNullOrWhiteSpace(connection))throw new AppException("backup-source-not-configured","A dedicated backup connection string is required.",503);
        var plain=await RunDumpAsync(connection,cancellationToken);
        var key=GetEncryptionKey();
        var nonce=RandomNumberGenerator.GetBytes(NonceSize);
        var cipher=new byte[plain.Length];
        var tag=new byte[TagSize];
        using(var aes=new AesGcm(key,TagSize))aes.Encrypt(nonce,plain,cipher,tag,Encoding.UTF8.GetBytes(jobId.ToString("N")));
        var encrypted=new byte[Magic.Length+NonceSize+TagSize+cipher.Length];
        Buffer.BlockCopy(Magic,0,encrypted,0,Magic.Length);
        Buffer.BlockCopy(nonce,0,encrypted,Magic.Length,NonceSize);
        Buffer.BlockCopy(tag,0,encrypted,Magic.Length+NonceSize,TagSize);
        Buffer.BlockCopy(cipher,0,encrypted,Magic.Length+NonceSize+TagSize,cipher.Length);
        var root=Path.GetFullPath(configuration["Backup:StoragePath"]??"./storage/backups");
        Directory.CreateDirectory(root);
        var keyPath=DateTimeOffset.UtcNow.ToString("yyyy/MM")+"/"+jobId.ToString("N")+".edubak";
        var full=Path.GetFullPath(Path.Combine(root,keyPath.Replace('/',Path.DirectorySeparatorChar)));
        if(!full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.Ordinal))throw new InvalidOperationException("Backup storage key escaped the configured directory.");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full,encrypted,cancellationToken);
        var hash=Convert.ToHexString(SHA256.HashData(encrypted)).ToLowerInvariant();
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(plain);
        return new BackupArtifact(keyPath,hash,encrypted.LongLength);
    }

    public async Task RestoreIsolatedAsync(BackupJob job,string confirmation,CancellationToken cancellationToken)
    {
        if(!configuration.GetValue<bool>("Backup:Restore:AllowExecution"))
            throw new AppException("restore-disabled","Restore execution is disabled until the recovery environment is explicitly configured.",503);
        var connection=configuration["Backup:Restore:TargetConnectionString"];
        if(string.IsNullOrWhiteSpace(connection))throw new AppException("restore-target-not-configured","An isolated restore target is required.",503);
        var target=new NpgsqlConnectionStringBuilder(connection);
        var prefix=configuration["Backup:Restore:TargetDatabasePrefix"]??"eduerp_restore_";
        var expected=$"RESTORE {job.Id:D} INTO {target.Database}";
        if(!target.Database.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||!string.Equals(confirmation,expected,StringComparison.Ordinal))
            throw new AppException("restore-target-rejected","Restore confirmation or isolated database name did not match.",403);
        var source=configuration["Backup:SourceConnectionString"];
        if(!string.IsNullOrWhiteSpace(source)&&string.Equals(new NpgsqlConnectionStringBuilder(source).Database,target.Database,StringComparison.OrdinalIgnoreCase))
            throw new AppException("restore-source-target-same","Restore target cannot be the source database.",422);
        var root=Path.GetFullPath(configuration["Backup:StoragePath"]??"./storage/backups");
        var full=Path.GetFullPath(Path.Combine(root,job.BackupKey.Replace('/',Path.DirectorySeparatorChar)));
        if(!full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.Ordinal)||!File.Exists(full))
            throw new AppException("backup-file-not-found","Encrypted backup artifact was not found.",404);
        var encrypted=await File.ReadAllBytesAsync(full,cancellationToken);
        var actualHash=Convert.ToHexString(SHA256.HashData(encrypted)).ToLowerInvariant();
        if(!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actualHash),Encoding.ASCII.GetBytes(job.Sha256)))
            throw new AppException("backup-integrity-failed","Backup checksum does not match the stored manifest.",409);
        if(encrypted.Length<Magic.Length+NonceSize+TagSize||!encrypted.AsSpan(0,Magic.Length).SequenceEqual(Magic))
            throw new AppException("backup-format-invalid","Backup archive format is invalid.",422);
        var nonce=encrypted.AsSpan(Magic.Length,NonceSize).ToArray();
        var tag=encrypted.AsSpan(Magic.Length+NonceSize,TagSize).ToArray();
        var cipher=encrypted.AsSpan(Magic.Length+NonceSize+TagSize).ToArray();
        var plain=new byte[cipher.Length];
        var key=GetEncryptionKey();
        using(var aes=new AesGcm(key,TagSize))
        {
            try{aes.Decrypt(nonce,cipher,tag,plain,Encoding.UTF8.GetBytes(job.Id.ToString("N")));}
            catch(CryptographicException){throw new AppException("backup-decryption-failed","Backup authentication tag is invalid.",409);}
        }
        CryptographicOperations.ZeroMemory(key);
        var temp=Path.Combine(Path.GetTempPath(),$"eduerp-restore-{Guid.NewGuid():N}.dump");
        try
        {
            await File.WriteAllBytesAsync(temp,plain,cancellationToken);
            await RunRestoreAsync(target,temp,cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if(File.Exists(temp))File.Delete(temp);
        }
    }

    private byte[] GetEncryptionKey()
    {
        var encoded=configuration["Backup:EncryptionKeyBase64"];
        if(string.IsNullOrWhiteSpace(encoded))throw new AppException("backup-key-not-configured","Backup encryption key is not configured.",503);
        byte[] key;
        try{key=Convert.FromBase64String(encoded);}catch(FormatException){throw new AppException("backup-key-invalid","Backup encryption key must be base64.",503);}
        if(key.Length!=32)throw new AppException("backup-key-invalid","Backup encryption key must decode to exactly 32 bytes.",503);
        return key;
    }

    private static async Task<byte[]> RunDumpAsync(string connection,CancellationToken cancellationToken)
    {
        var builder=new NpgsqlConnectionStringBuilder(connection);
        var start=new ProcessStartInfo("pg_dump"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
        start.ArgumentList.Add("--format=custom");start.ArgumentList.Add("--no-owner");start.ArgumentList.Add("--no-acl");
        start.ArgumentList.Add("--host");start.ArgumentList.Add(builder.Host);start.ArgumentList.Add("--port");start.ArgumentList.Add(builder.Port.ToString());
        start.ArgumentList.Add("--username");start.ArgumentList.Add(builder.Username);start.ArgumentList.Add("--dbname");start.ArgumentList.Add(builder.Database);
        start.Environment["PGPASSWORD"]=builder.Password;
        start.Environment["PGSSLMODE"]=builder.SslMode.ToString().ToLowerInvariant();
        using var process=Process.Start(start)??throw new AppException("backup-process-unavailable","pg_dump could not be started. Install PostgreSQL client tools.",503);
        await using var archive=new MemoryStream();
        var outputTask=process.StandardOutput.BaseStream.CopyToAsync(archive,cancellationToken);
        var errorTask=process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);await outputTask;
        var error=await errorTask;
        if(process.ExitCode!=0)throw new AppException("backup-failed",$"pg_dump failed with exit code {process.ExitCode}. {error[..Math.Min(error.Length,300)]}",503);
        return archive.ToArray();
    }

    private static async Task RunRestoreAsync(NpgsqlConnectionStringBuilder builder,string archive,CancellationToken cancellationToken)
    {
        var start=new ProcessStartInfo("pg_restore"){RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
        start.ArgumentList.Add("--exit-on-error");start.ArgumentList.Add("--clean");start.ArgumentList.Add("--if-exists");
        start.ArgumentList.Add("--no-owner");start.ArgumentList.Add("--no-acl");
        start.ArgumentList.Add("--host");start.ArgumentList.Add(builder.Host);start.ArgumentList.Add("--port");start.ArgumentList.Add(builder.Port.ToString());
        start.ArgumentList.Add("--username");start.ArgumentList.Add(builder.Username);start.ArgumentList.Add("--dbname");start.ArgumentList.Add(builder.Database);
        start.ArgumentList.Add(archive);
        start.Environment["PGPASSWORD"]=builder.Password;start.Environment["PGSSLMODE"]=builder.SslMode.ToString().ToLowerInvariant();
        using var process=Process.Start(start)??throw new AppException("restore-process-unavailable","pg_restore could not be started.",503);
        var errorTask=process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var error=await errorTask;
        if(process.ExitCode!=0)throw new AppException("restore-failed",$"pg_restore failed with exit code {process.ExitCode}. {error[..Math.Min(error.Length,300)]}",503);
    }
}
