using Scalar.AspNetCore;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

// Outside Development there is no key yet, so every token is rejected.
var devKey = builder.Environment.IsDevelopment() ? DevLogin.CreateKey() : null;
builder.Services.AddAuthentication().AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new() { ValidIssuer = "arkos", ValidAudience = "artex", NameClaimType = "name", IssuerSigningKey = devKey };
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Off by choice: Scalar's toolbar with its advert, its AI chat and its telemetry.
    app.MapScalarApiReference(options => options.HideDeveloperTools().DisableAgent().DisableTelemetry());
}

app.MapGet("/", () => "Hello World!").AllowAnonymous();
if (devKey is not null) app.MapDevLogin(devKey);

app.Run();
