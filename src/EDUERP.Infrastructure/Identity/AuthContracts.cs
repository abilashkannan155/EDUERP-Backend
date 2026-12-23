namespace EDUERP.Infrastructure.Identity;

public sealed record BootstrapRequest(string BootstrapKey,string InstitutionName,string InstitutionSlug,string BranchName,string BranchCode,string Email,string Password,string DisplayName);
public sealed record LoginRequest(string Email,string Password,Guid TenantId,Guid? BranchId,string? AuthenticatorCode);
public sealed record RefreshRequest(string RefreshToken);
public sealed record PasswordForgotRequest(string Email);
public sealed record PasswordResetRequest(string Email,string Token,string NewPassword);
public sealed record MfaVerifyRequest(string Code);
public sealed record AuthResponse(string AccessToken,string RefreshToken,DateTimeOffset ExpiresAt,Guid UserId,string Email,string DisplayName,Guid TenantId,Guid? BranchId,string RoleCode);
public sealed record LoginResult(bool RequiresTwoFactor,AuthResponse? Tokens);
