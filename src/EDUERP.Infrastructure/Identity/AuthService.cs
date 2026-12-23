using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EDUERP.Application;
using EDUERP.Domain;
using EDUERP.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace EDUERP.Infrastructure.Identity;

public sealed class AuthService(
    UserManager<AppUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    AppDbContext db,
    IConfiguration configuration,
    ICurrentTenant currentTenant,
    ITenantScopeSetter tenantScopeSetter,
    IEmailSender emailSender,
    ILogger<AuthService> logger)
{
    private static readonly TimeSpan AccessLifetime=TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshLifetime=TimeSpan.FromDays(14);

    public async Task<AuthResponse> BootstrapAsync(BootstrapRequest request,string ip,CancellationToken cancellationToken)
    {
        var expected=configuration["Bootstrap:Key"];
        if(string.IsNullOrWhiteSpace(expected))throw new AppException("bootstrap-disabled","First-administrator bootstrap is disabled until Bootstrap:Key is configured.",503);
        var supplied=Encoding.UTF8.GetBytes(request.BootstrapKey??"");
        var configured=Encoding.UTF8.GetBytes(expected);
        if(supplied.Length!=configured.Length||!CryptographicOperations.FixedTimeEquals(supplied,configured))
            throw new AppException("bootstrap-invalid","Bootstrap authorization was not accepted.",401);
        using var bootstrapScope=tenantScopeSetter.BeginScope(null,null,null,true);
        if(await users.Users.AnyAsync(cancellationToken))throw new AppException("bootstrap-complete","Initial administrator has already been created.",409);
        if(string.IsNullOrWhiteSpace(request.InstitutionName)||string.IsNullOrWhiteSpace(request.InstitutionSlug)||string.IsNullOrWhiteSpace(request.BranchName)||string.IsNullOrWhiteSpace(request.Email))
            throw new AppException("bootstrap-invalid-input","Institution, branch and administrator details are required.",422);
        if(request.Password.Length<14)throw new AppException("weak-password","Initial administrator password must contain at least 14 characters.",422);

        await using var transaction=await db.Database.BeginTransactionAsync(cancellationToken);
        var tenant=new Tenant{Name=request.InstitutionName.Trim(),Slug=request.InstitutionSlug.Trim().ToLowerInvariant()};
        var branch=new Branch{TenantId=tenant.Id,Name=request.BranchName.Trim(),Code=request.BranchCode.Trim().ToUpperInvariant()};
        db.Tenants.Add(tenant);db.Branches.Add(branch);
        var user=new AppUser{Id=Guid.NewGuid(),UserName=request.Email.Trim(),Email=request.Email.Trim(),EmailConfirmed=false,DisplayName=request.DisplayName.Trim()};
        var created=await users.CreateAsync(user,request.Password);
        EnsureIdentity(created);
        const string roleCode="InstitutionAdmin";
        if(!await roles.RoleExistsAsync(roleCode))EnsureIdentity(await roles.CreateAsync(new IdentityRole<Guid>{Id=Guid.NewGuid(),Name=roleCode,NormalizedName=roleCode.ToUpperInvariant()}));
        EnsureIdentity(await users.AddToRoleAsync(user,roleCode));
        db.TenantMemberships.Add(new TenantMembership{TenantId=tenant.Id,BranchId=null,UserId=user.Id,RoleCode=roleCode});
        foreach(var module in ModuleCatalog.All)
        foreach(var action in PermissionActions.All)
            db.RolePermissions.Add(new RolePermission{RoleCode=roleCode,ModuleCode=module.Code,Action=action});
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await IssueTokensAsync(user,tenant.Id,null,roleCode,ip,cancellationToken);
    }

    public async Task<LoginResult> LoginAsync(LoginRequest request,string ip,CancellationToken cancellationToken)
    {
        var user=await users.FindByEmailAsync(request.Email.Trim());
        if(user is null||!user.IsActive)throw new AppException("invalid-credentials","Email or password is incorrect.",401);
        if(await users.IsLockedOutAsync(user))throw new AppException("account-locked","Sign-in is temporarily locked. Try again later.",423);
        if(!await users.CheckPasswordAsync(user,request.Password))
        {
            await users.AccessFailedAsync(user);
            throw new AppException("invalid-credentials","Email or password is incorrect.",401);
        }
        await users.ResetAccessFailedCountAsync(user);
        using var loginScope=tenantScopeSetter.BeginScope(request.TenantId,request.BranchId,user.Id);
        var membership=await db.TenantMemberships.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(x=>x.UserId==user.Id&&x.TenantId==request.TenantId&&x.IsActive&&
                (request.BranchId==null?x.BranchId==null:(x.BranchId==null||x.BranchId==request.BranchId)),cancellationToken);
        if(membership is null)throw new AppException("tenant-access-denied","The account is not an active member of this institution/branch.",403);
        if(user.TwoFactorEnabled)
        {
            if(string.IsNullOrWhiteSpace(request.AuthenticatorCode))return new LoginResult(true,null);
            var valid=await users.VerifyTwoFactorTokenAsync(user,TokenOptions.DefaultAuthenticatorProvider,request.AuthenticatorCode.Replace(" ","",StringComparison.Ordinal));
            if(!valid)throw new AppException("invalid-mfa-code","Authenticator code is invalid.",401);
        }
        user.LastLoginAt=DateTimeOffset.UtcNow;
        await users.UpdateAsync(user);
        return new LoginResult(false,await IssueTokensAsync(user,membership.TenantId,request.BranchId,membership.RoleCode,ip,cancellationToken));
    }

    public async Task<AuthResponse> RefreshAsync(string presentedToken,string ip,CancellationToken cancellationToken)
    {
        if(string.IsNullOrWhiteSpace(presentedToken))throw new AppException("refresh-invalid","Refresh token is required.",401);
        var hash=HashToken(presentedToken);
        var stored=await db.RefreshTokens.IgnoreQueryFilters().FirstOrDefaultAsync(x=>x.TokenHash==hash,cancellationToken);
        if(stored is null||stored.RevokedAt is not null||stored.ExpiresAt<=DateTimeOffset.UtcNow)
            throw new AppException("refresh-invalid","Refresh token is expired, revoked or unknown.",401);
        var user=await users.FindByIdAsync(stored.UserId.ToString());
        if(user is null||!user.IsActive)throw new AppException("refresh-invalid","The account is not active.",401);
        var membership=await db.TenantMemberships.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(x=>x.UserId==user.Id&&x.TenantId==stored.TenantId&&x.BranchId==stored.BranchId&&x.IsActive,cancellationToken);
        if(membership is null)throw new AppException("refresh-invalid","Institution membership is no longer active.",403);
        await using var transaction=await db.Database.BeginTransactionAsync(cancellationToken);
        var response=await IssueTokensAsync(user,stored.TenantId,stored.BranchId,membership.RoleCode,ip,cancellationToken);
        stored.RevokedAt=DateTimeOffset.UtcNow;
        stored.ReplacedByTokenHash=HashToken(response.RefreshToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return response;
    }

    public async Task RevokeAsync(string presentedToken,CancellationToken cancellationToken)
    {
        if(string.IsNullOrWhiteSpace(presentedToken))return;
        var hash=HashToken(presentedToken);
        var stored=await db.RefreshTokens.IgnoreQueryFilters().FirstOrDefaultAsync(x=>x.TokenHash==hash,cancellationToken);
        if(stored is null||stored.RevokedAt is not null)return;
        stored.RevokedAt=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ForgotPasswordAsync(string email,CancellationToken cancellationToken)
    {
        var user=await users.FindByEmailAsync(email.Trim());
        if(user is null||!user.IsActive)return;
        var token=await users.GeneratePasswordResetTokenAsync(user);
        var frontend=configuration["Frontend:PasswordResetUrl"];
        if(string.IsNullOrWhiteSpace(frontend)){logger.LogWarning("Password reset URL is not configured; recovery message was not sent.");return;}
        var link=$"{frontend}?email={Uri.EscapeDataString(user.Email??"")}&token={Uri.EscapeDataString(token)}";
        try{await emailSender.SendAsync(user.Email??email,"EDUERP password reset",$"Use this one-time link to reset your password: {link}",cancellationToken);}
        catch(Exception exception){logger.LogError(exception,"Password recovery provider failed. No reset token was returned to the caller.");}
    }

    public async Task ResetPasswordAsync(PasswordResetRequest request,CancellationToken cancellationToken)
    {
        var user=await users.FindByEmailAsync(request.Email.Trim());
        if(user is null)throw new AppException("reset-invalid","Password reset token is invalid or expired.",400);
        var result=await users.ResetPasswordAsync(user,request.Token,request.NewPassword);
        EnsureIdentity(result);
        await db.RefreshTokens.IgnoreQueryFilters().Where(x=>x.UserId==user.Id&&x.RevokedAt==null).ExecuteUpdateAsync(setters=>setters.SetProperty(x=>x.RevokedAt,DateTimeOffset.UtcNow),cancellationToken);
    }

    public async Task<string> BeginMfaSetupAsync(CancellationToken cancellationToken)
    {
        var user=await GetCurrentUserAsync(cancellationToken);
        if(await users.GetAuthenticatorKeyAsync(user) is null)EnsureIdentity(await users.ResetAuthenticatorKeyAsync(user));
        var key=await users.GetAuthenticatorKeyAsync(user)??throw new InvalidOperationException("Authenticator key could not be generated.");
        var issuer=configuration["Jwt:Issuer"]??"EDUERP";
        var label=Uri.EscapeDataString($"{issuer}:{user.Email}");
        return $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString(issuer)}&digits=6";
    }

    public async Task EnableMfaAsync(string code,CancellationToken cancellationToken)
    {
        var user=await GetCurrentUserAsync(cancellationToken);
        var valid=await users.VerifyTwoFactorTokenAsync(user,TokenOptions.DefaultAuthenticatorProvider,code.Replace(" ","",StringComparison.Ordinal));
        if(!valid)throw new AppException("invalid-mfa-code","Authenticator code is invalid.",400);
        EnsureIdentity(await users.SetTwoFactorEnabledAsync(user,true));
        await db.RefreshTokens.IgnoreQueryFilters().Where(x=>x.UserId==user.Id&&x.RevokedAt==null).ExecuteUpdateAsync(setters=>setters.SetProperty(x=>x.RevokedAt,DateTimeOffset.UtcNow),cancellationToken);
    }

    public async Task DisableMfaAsync(string password,string code,CancellationToken cancellationToken)
    {
        var user=await GetCurrentUserAsync(cancellationToken);
        if(!await users.CheckPasswordAsync(user,password))throw new AppException("invalid-credentials","Password is incorrect.",401);
        if(!await users.VerifyTwoFactorTokenAsync(user,TokenOptions.DefaultAuthenticatorProvider,code.Replace(" ","",StringComparison.Ordinal)))
            throw new AppException("invalid-mfa-code","Authenticator code is invalid.",401);
        EnsureIdentity(await users.SetTwoFactorEnabledAsync(user,false));
        await users.ResetAuthenticatorKeyAsync(user);
    }

    private async Task<AppUser> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        if(currentTenant.UserId is null)throw new AppException("authentication-required","Authentication is required.",401);
        return await users.FindByIdAsync(currentTenant.UserId.Value.ToString())??throw new AppException("user-not-found","User was not found.",404);
    }

    private async Task<AuthResponse> IssueTokensAsync(AppUser user,Guid tenantId,Guid? branchId,string roleCode,string ip,CancellationToken cancellationToken)
    {
        var signingKey=configuration["Jwt:SigningKey"];
        if(string.IsNullOrWhiteSpace(signingKey)||Encoding.UTF8.GetByteCount(signingKey)<32)
            throw new AppException("auth-not-configured","JWT signing key must be configured with at least 256 bits of secret material.",503);
        var issuer=configuration["Jwt:Issuer"]??"EDUERP";
        var audience=configuration["Jwt:Audience"]??"EDUERP.Client";
        var now=DateTimeOffset.UtcNow;
        var expires=now.Add(AccessLifetime);
        var permissions=await db.RolePermissions.AsNoTracking().Where(x=>x.RoleCode==roleCode).ToListAsync(cancellationToken);
        var claims=new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub,user.Id.ToString()),
            new(ClaimTypes.NameIdentifier,user.Id.ToString()),
            new(ClaimTypes.Name,user.DisplayName),
            new(ClaimTypes.Email,user.Email??""),
            new("tenant_id",tenantId.ToString()),
            new("edu_role",roleCode),
            new(JwtRegisteredClaimNames.Jti,Guid.NewGuid().ToString("N"))
        };
        if(branchId is not null)claims.Add(new Claim("branch_id",branchId.Value.ToString()));
        foreach(var permission in permissions)claims.Add(new Claim("permission",$"{permission.ModuleCode}:{permission.Action}"));
        var key=new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var credentials=new SigningCredentials(key,SecurityAlgorithms.HmacSha256);
        var jwt=new JwtSecurityToken(issuer,audience,claims,now.UtcDateTime,expires.UtcDateTime,credentials);
        var accessToken=new JwtSecurityTokenHandler().WriteToken(jwt);
        var refreshToken=Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        db.RefreshTokens.Add(new RefreshToken
        {
            TenantId=tenantId,BranchId=branchId,UserId=user.Id,TokenHash=HashToken(refreshToken),
            ExpiresAt=now.Add(RefreshLifetime),CreatedByIp=ip
        });
        await db.SaveChangesAsync(cancellationToken);
        return new AuthResponse(accessToken,refreshToken,expires,user.Id,user.Email??"",user.DisplayName,tenantId,branchId,roleCode);
    }

    private static string HashToken(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    private static void EnsureIdentity(IdentityResult result)
    {
        if(!result.Succeeded)throw new AppException("identity-operation-failed",string.Join("; ",result.Errors.Select(x=>x.Code)),422);
    }
}
