using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Artex.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;

namespace Artex.Api.Tests;

// All classes marked [Collection("database")] share one app, one throw-away PostgreSQL and one throw-away Azurite. Needs Docker running.
[CollectionDefinition("database")]
public class DatabaseCollection : ICollectionFixture<ArtexApp>;

public class ArtexApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer database = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly AzuriteContainer blobs = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0").Build();

    public FakeAi Ai { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Artex", database.GetConnectionString())
            .UseSetting("ConnectionStrings:Blobs", blobs.GetConnectionString())
            // The tests run the jobs themselves, one by one.
            .ConfigureTestServices(services =>
            {
                services.Remove(services.Single(s => s.ImplementationType == typeof(JobWorker)));
                services.AddSingleton<JobWorker>();
                services.AddSingleton<IChatClient>(Ai);
            });

    // Every test app starts the job worker. Without this it would take jobs from the developer's own database and pay for them with the developer's key.
    [ModuleInitializer]
    internal static void HideUserSecrets()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Artex", "");
        Environment.SetEnvironmentVariable("Anthropic__ApiKey", "");
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(database.StartAsync(), blobs.StartAsync());
        await Query(db => db.Database.MigrateAsync());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await database.DisposeAsync();
        await blobs.DisposeAsync();
    }

    public async Task Query(Func<ArtexDbContext, Task> query)
    {
        using var scope = Services.CreateScope();
        await query(scope.ServiceProvider.GetRequiredService<ArtexDbContext>());
    }

    public async Task<HttpClient> SignIn(string name = "Ani", Guid? userId = null)
    {
        var client = CreateClient();
        var login = await client.PostAsync($"/dev/login?userId={userId ?? Guid.NewGuid()}&name={name}", null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await login.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        return client;
    }
}

static class Json
{
    public static async Task<JsonElement> Read(this Task<HttpResponseMessage> call) =>
        await (await call).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    public static Guid Id(this JsonElement item) => item.GetProperty("id").GetGuid();
}
