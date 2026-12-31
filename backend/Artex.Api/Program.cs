using Artex.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// Small pool: Arkos and Artex share the connection limit of one Azure server.
builder.Services.AddDbContext<ArtexDbContext>(options => options.UseNpgsql(
    new NpgsqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Artex")) { MaxPoolSize = 10 }.ConnectionString));

// Outside Development there is no key yet, so every token is rejected.
var devKey = builder.Environment.IsDevelopment() ? DevLogin.CreateKey() : null;
builder.Services.AddAuthentication().AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new() { ValidIssuer = "arkos", ValidAudience = "artex", NameClaimType = "name", IssuerSigningKey = devKey };
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

app.MapGet("/", () => "Hello World!").AllowAnonymous();
if (devKey is not null) app.MapDevLogin(devKey);

app.Run();
