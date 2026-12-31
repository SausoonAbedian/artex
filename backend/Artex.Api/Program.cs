using System.Diagnostics;
using Anthropic;
using Artex.Api.Data;
using Artex.Api.Documents;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Npgsql;
using Scalar.AspNetCore;

// DocumentText starts this program a second time to read an untrusted file.
if (args is [DocumentTextWorker.Argument, var documentType]) Environment.Exit(DocumentTextWorker.Run(documentType));

var builder = WebApplication.CreateBuilder(args);

// Small pool: Arkos and Artex share the connection limit of one Azure server.
builder.Services.AddDbContext<ArtexDbContext>(options => options.UseNpgsql(
    new NpgsqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Artex")) { MaxPoolSize = 10 }.ConnectionString));

builder.Services.AddSingleton(_ =>
{
    var blobs = new BlobContainerClient(builder.Configuration.GetConnectionString("Blobs"), builder.Configuration["BlobContainer"]);
    // Staging and live get a container made beforehand: there Artex may only use its own.
    if (builder.Environment.IsDevelopment()) blobs.CreateIfNotExists();
    return blobs;
});

// Outside Development there is no key yet, so every token is rejected.
var devKey = builder.Environment.IsDevelopment() ? DevLogin.CreateKey() : null;
builder.Services.AddAuthentication().AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new() { ValidIssuer = "arkos", ValidAudience = "artex", NameClaimType = "name", IssuerSigningKey = devKey };
    options.Events = new()
    {
        OnTokenValidated = context =>
        {
            if (!CurrentUser.IsComplete(context.Principal!)) context.Fail("The token needs a GUID as sub and a name.");
            return Task.CompletedTask;
        },
    };
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddProblemDetails();
// In Development a bad request throws by default, and the logged exception quotes the value the client sent.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddOpenApi();
builder.Services.AddValidation();

// Without a key Artex still runs; only the AI jobs fail, and they say why.
if (builder.Configuration["Anthropic:ApiKey"] is { Length: > 0 } anthropicKey)
{
    // The client must not try again by itself: each try can cost money, and nobody would see it.
    builder.Services.AddSingleton(_ => new AnthropicClient { ApiKey = anthropicKey, MaxRetries = 0 }.AsIChatClient());
}
builder.Services.AddScoped<Ai>();
builder.Services.AddScoped<JobQueue>();
builder.Services.AddHostedService<JobWorker>();

var app = builder.Build();

app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    var start = Stopwatch.GetTimestamp();
    try
    {
        await next(context);
    }
    finally
    {
        var elapsed = Stopwatch.GetElapsedTime(start);
        if (elapsed >= TimeSpan.FromSeconds(1))
        {
            // The route pattern, not the URL: a path or query string can hold a token.
            app.Logger.LogWarning("Slow request: {Method} {Route} took {ElapsedMs} ms",
                context.Request.Method, (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText, (long)elapsed.TotalMilliseconds);
        }
    }
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    // Off by choice: Scalar's toolbar with its advert, its AI chat and its telemetry.
    app.MapScalarApiReference(options => options.HideDeveloperTools().DisableAgent().DisableTelemetry())
        .AllowAnonymous();
}

app.MapGet("/", () => "Hello World!").AllowAnonymous();
app.MapAiEndpoints();
if (devKey is not null) app.MapDevLogin(devKey);

var api = app.MapGroup("").AddEndpointFilter(CurrentUser.Save);
api.MapProjects();
api.MapTasks();
api.MapDocuments();
api.MapJobs();
api.MapDrafts();
api.MapTaskLinks();
api.MapTimeEntries();

app.Run();
