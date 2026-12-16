using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using RoboStand.Core;

namespace RoboStand.Api;

public sealed class JwtTokenService(IConfiguration configuration)
{
    public string CreateToken(AppUser user)
    {
        string key = configuration["Jwt:Key"]!;
        string issuer = configuration["Jwt:Issuer"] ?? "RoboStand.Local";
        string audience = configuration["Jwt:Audience"] ?? "RoboStand.Local";
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        Claim[] claims =
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Role, user.RoleName)
        ];
        var token = new JwtSecurityToken(issuer, audience, claims,
            expires: DateTime.UtcNow.AddHours(2), signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
