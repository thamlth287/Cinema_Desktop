using System.Security.Claims;
using System.Text;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CinemaPOS.Api.Services;

public class TokenService(IOptions<JwtSettings> options)
{
    private readonly JwtSettings _jwt = options.Value;

    public (string Token, DateTime ExpiresAtUtc) Create(Employee emp, PosTerminal? terminal)
    {
        var expires = DateTime.UtcNow.AddHours(_jwt.ExpireHours);

        var claims = new List<Claim>
        {
            new(AppClaims.EmployeeId, emp.Id.ToString()),
            new(AppClaims.EmployeeCode, emp.Code),
            new(AppClaims.Name, emp.FullName),
            new(AppClaims.Role, emp.Role),
        };
        if (emp.CinemaId is int cid) claims.Add(new(AppClaims.CinemaId, cid.ToString()));
        if (emp.RegionId is int rid) claims.Add(new(AppClaims.RegionId, rid.ToString()));
        if (terminal is not null) claims.Add(new(AppClaims.TerminalId, terminal.Id.ToString()));
        claims.Add(new(AppClaims.LoginAt, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            Expires = expires,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key)),
                SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
