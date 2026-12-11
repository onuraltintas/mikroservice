using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EduPlatform.Shared.Security.Configuration;
using Identity.Application.Interfaces;
using Identity.Domain.Entities;
using Identity.Domain.Enums;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Identity.Infrastructure.Services;

public class TokenService : ITokenService
{
    private readonly IConfiguration _configuration;
    private readonly IConfigurationService _configService;

    public TokenService(IConfiguration configuration, IConfigurationService configService)
    {
        _configuration = configuration;
        _configService = configService;
    }

    public async Task<string> GenerateAccessTokenAsync(
        User user,
        DateTimeOffset? mfaVerifiedAt = null,
        PlatformProduct? product = null)
    {
        try 
        {
            var keyRing = JwtKeyRing.FromConfiguration(_configuration);
            
            var issuer = _configuration["JWT_ISSUER"]
                        ?? _configuration["Jwt:Issuer"]
                        ?? throw new InvalidOperationException("JWT_ISSUER is not configured.");
            var audience = _configuration["JWT_AUDIENCE"]
                          ?? _configuration["Jwt:Audience"]
                          ?? throw new InvalidOperationException("JWT_AUDIENCE is not configured.");
            
            var expiryMinutes = await GetAccessTokenLifetimeMinutesAsync();

            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(keyRing.ActiveSecret))
            {
                KeyId = keyRing.ActiveKeyId
            };
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
            var issuedAt = DateTime.UtcNow;

            var claims = new List<Claim>
            {
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(JwtRegisteredClaimNames.Iat, new DateTimeOffset(issuedAt).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)
            };

            // 11.12.2026 live test: the apps greet the person and a class list shows their name (maxöğren showed the e-mail).
            if (!string.IsNullOrWhiteSpace(user.FirstName)) claims.Add(new Claim(JwtRegisteredClaimNames.GivenName, user.FirstName));
            if (!string.IsNullOrWhiteSpace(user.LastName)) claims.Add(new Claim(JwtRegisteredClaimNames.FamilyName, user.LastName));

            if (product.HasValue)
            {
                claims.Add(new Claim("platform_product", product.Value.ToRouteValue()));
            }

            if (mfaVerifiedAt.HasValue)
            {
                claims.Add(new Claim("amr", "mfa"));
                claims.Add(new Claim("auth_time", mfaVerifiedAt.Value.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64));
            }

            if (user.Roles != null)
            {
                foreach (var userRole in user.GetRolesForProductScope(product))
                {
                    // Skip deleted roles
                    if (userRole.Role != null && !userRole.Role.IsDeleted)
                    {
                        claims.Add(new Claim(ClaimTypes.Role, userRole.Role.Name));

                        var permissions = string.Equals(
                            userRole.Role.Name,
                            Identity.Domain.Enums.UserRole.SystemAdmin.ToString(),
                            StringComparison.OrdinalIgnoreCase)
                                ? Identity.Domain.Constants.Permissions.GetAll()
                                    .Concat(userRole.Role.Permissions?.Select(permission => permission.Permission) ?? [])
                                : userRole.Role.Permissions?.Select(permission => permission.Permission)
                                    ?? [];

                        foreach (var permission in permissions)
                        {
                            if (!string.Equals(
                                    userRole.Role.Name,
                                    Identity.Domain.Enums.UserRole.SystemAdmin.ToString(),
                                    StringComparison.OrdinalIgnoreCase)
                                && !PlatformPermissionScope.IsAllowed(permission, product))
                            {
                                continue;
                            }

                            if (!claims.Any(c => c.Type == "permission" && c.Value == permission))
                            {
                                claims.Add(new Claim("permission", permission));
                            }
                        }
                    }
                }
            }

            var token = new JwtSecurityToken(
                issuer: issuer,
                audience: audience,
                claims: claims,
                notBefore: issuedAt,
                expires: issuedAt.AddMinutes(expiryMinutes),
                signingCredentials: credentials);

            if (!string.IsNullOrWhiteSpace(keyRing.ActiveKeyId))
            {
                token.Header["kid"] = keyRing.ActiveKeyId;
            }

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("JWT generation failed.", ex);
        }
    }

    public async Task<int> GetAccessTokenLifetimeMinutesAsync()
    {
        var dynamicValue = await _configService
            .GetConfigurationValueAsync("Auth.TokenLifetime", CancellationToken.None);
        var configuredValue = dynamicValue
            ?? Environment.GetEnvironmentVariable("JWT_EXPIRY_MINUTES")
            ?? _configuration["JWT_EXPIRY_MINUTES"];

        return int.TryParse(configuredValue, out var minutes) && minutes is >= 1 and <= 1440
            ? minutes
            : 30;
    }

    public RefreshToken GenerateRefreshToken(
        Guid userId,
        string ipAddress,
        bool isPersistent = true,
        DateTimeOffset? mfaVerifiedAt = null,
        PlatformProduct? product = null)
    {
        var expiryDaysStr = Environment.GetEnvironmentVariable("JWT_REFRESH_TOKEN_EXPIRY_DAYS")
                            ?? _configuration["JWT_REFRESH_TOKEN_EXPIRY_DAYS"]
                            ?? "7"; // Default 7 days
        
        if (!int.TryParse(expiryDaysStr, out var expiryDays)) expiryDays = 7;
        
        var randomNumber = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomNumber);
        var token = Convert.ToBase64String(randomNumber);

        return RefreshToken.Create(
            userId, 
            token, 
            DateTime.UtcNow.AddDays(expiryDays), 
            ipAddress,
            isPersistent,
            mfaVerifiedAt,
            product
        );
    }
}
