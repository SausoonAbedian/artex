using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Artex.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Artex.Api.Tests;

// All classes marked [Collection("database")] share one app and one throw-away PostgreSQL. Needs Docker running.
[CollectionDefinition("database")]
public class DatabaseCollection : ICollectionFixture<ArtexApp>;

public class ArtexApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer database = new PostgreSqlBuilder("postgres:17-alpine").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development").UseSetting("ConnectionStrings:Artex", database.GetConnectionString());

    public async Task InitializeAsync()
    {
        await database.StartAsync();
        await Query(db => db.Database.MigrateAsync());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await database.DisposeAsync();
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
