using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

// Development only: stands in for Arkos until it has users.
static class DevLogin
{
    // Made fresh at each start and never saved, so a restart ends all test tokens.
    public static SecurityKey CreateKey() => new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    public static void MapDevLogin(this WebApplication app, SecurityKey key) =>
        app.MapPost("/dev/login", (Guid userId, string name) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "arkos",
            Audience = "artex",
            Claims = new Dictionary<string, object> { ["sub"] = userId.ToString(), ["name"] = name },
            Expires = DateTime.UtcNow.AddHours(8),
            SigningCredentials = new(key, SecurityAlgorithms.EcdsaSha256),
        })).AllowAnonymous();
}
