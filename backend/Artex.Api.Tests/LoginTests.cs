using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Artex.Api.Tests;

public class LoginTests
{
    const string UserId = "0197f3c2-7a4e-7b61-9d3a-5c8e21f04b17";

    static WebApplicationFactory<Program> App(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment(environment));

    static SecurityKey? TrustedKey(WebApplicationFactory<Program> app) =>
        app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("Bearer").TokenValidationParameters.IssuerSigningKey;

    // No protected endpoint exists yet: an unknown path answers 404 to a valid token and 401 to anything else.
    static async Task<HttpStatusCode> Call(WebApplicationFactory<Program> app, string? token)
    {
        var client = app.CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await client.GetAsync("/unknown")).StatusCode;
    }

    static async Task<string> Login(WebApplicationFactory<Program> app)
    {
        var response = await app.CreateClient().PostAsync($"/dev/login?userId={UserId}&name=Ani", null);
        return await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
    }

    static string Token(SecurityKey? key, DateTime expires, string issuer = "arkos", string audience = "artex", string sub = UserId, string name = "Ani") =>
        new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = new Dictionary<string, object> { ["sub"] = sub, ["name"] = name },
            Expires = expires,
            SigningCredentials = key is null ? null : new(key, SecurityAlgorithms.EcdsaSha256),
        });

    [Fact]
    public async Task Development_accepts_the_login_token_and_reads_the_user()
    {
        await using var app = App("Development");
        var token = await Login(app);

        Assert.Equal(HttpStatusCode.NotFound, await Call(app, token));
        var context = await app.Server.SendAsync(c => c.Request.Headers.Authorization = $"Bearer {token}");
        Assert.Equal(UserId, context.User.FindFirst("sub")?.Value);
        Assert.Equal("Ani", context.User.Identity?.Name);
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task Outside_Development_there_is_no_login_and_no_trusted_key(string environment)
    {
        await using var app = App(environment);
        await using var development = App("Development");

        Assert.DoesNotContain(app.Services.GetRequiredService<EndpointDataSource>().Endpoints,
            e => e is RouteEndpoint r && r.RoutePattern.RawText!.Contains("login"));
        Assert.Null(TrustedKey(app));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, await Login(development)));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task Bad_tokens_are_rejected(string environment)
    {
        await using var app = App(environment);
        // In Development the app's own key, so that only the named fault can be the reason.
        var key = TrustedKey(app) ?? new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        var otherKey = new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        var later = DateTime.UtcNow.AddHours(1);

        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(null, later)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(otherKey, later)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(key, DateTime.UtcNow.AddHours(-1))));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(key, later, issuer: "other")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(key, later, audience: "other")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(key, later, sub: "42")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(app, Token(key, later, name: " ")));
    }

    [Theory]
    [InlineData("userId=42&name=Ani")]
    [InlineData("name=Ani")]
    public async Task Development_login_needs_a_guid(string query)
    {
        await using var app = App("Development");

        var response = await app.CreateClient().PostAsync($"/dev/login?{query}", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
