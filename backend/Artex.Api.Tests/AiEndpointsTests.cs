using System.Net;
using System.Net.Http.Headers;
using Artex.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Artex.Api.Tests;

// No database here: these requests must be turned away before one is needed.
public class AiEndpointsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    readonly WebApplicationFactory<Program> app = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));

    [Theory]
    [InlineData("GET", "/ai-models")]
    [InlineData("POST", "/ai-models")]
    [InlineData("DELETE", "/ai-models/019b7281-6c00-7a51-9c1e-5d0b6f3a2e01")]
    [InlineData("GET", "/ai-settings")]
    [InlineData("PUT", "/ai-settings/Drafting")]
    public async Task Every_call_needs_a_token(string method, string path)
    {
        var response = await app.CreateClient().SendAsync(new(new(method), path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/ai-models", "{}")]
    [InlineData("POST", "/ai-models", """{"name":""}""")]
    [InlineData("POST", "/ai-models", """{"name":"gpt-5"}""")]
    [InlineData("POST", "/ai-models", """{"name":"claude-haiku-5-5\n"}""")]
    [InlineData("GET", "/ai-models?page=0", null)]
    [InlineData("GET", "/ai-models?page=2147483647", null)]
    [InlineData("GET", "/ai-models?pageSize=101", null)]
    [InlineData("GET", "/ai-settings?pageSize=0", null)]
    [InlineData("PUT", "/ai-settings/other", """{"modelId":"019b7281-6c00-7a51-9c1e-5d0b6f3a2e01"}""")]
    public async Task Bad_input_is_rejected(string method, string path, string? json)
    {
        var client = app.CreateClient();
        var login = await client.PostAsync("/dev/login?userId=0197f3c2-7a4e-7b61-9d3a-5c8e21f04b17&name=Ani", null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await login.Content.ReadAsStringAsync());

        var response = await client.SendAsync(new(new(method), path)
        {
            Content = json is null ? null : new StringContent(json, new MediaTypeHeaderValue("application/json")),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void Database_refuses_to_delete_a_model_that_a_job_uses()
    {
        using var scope = app.Services.CreateScope();
        var setting = scope.ServiceProvider.GetRequiredService<ArtexDbContext>().Model.FindEntityType(typeof(AiSetting))!;

        Assert.Equal(DeleteBehavior.Restrict, Assert.Single(setting.GetForeignKeys()).DeleteBehavior);
    }
}
