using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Artex.Api.Tests;

public class ApiDocsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("Development", "/openapi/v1.json", HttpStatusCode.OK)]
    [InlineData("Development", "/scalar", HttpStatusCode.OK)]
    [InlineData("Production", "/openapi/v1.json", HttpStatusCode.Unauthorized)]
    [InlineData("Production", "/scalar", HttpStatusCode.Unauthorized)]
    public async Task Api_docs_answer_only_in_development(string environment, string path, HttpStatusCode expected)
    {
        using var app = factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment));

        var response = await app.CreateClient().GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
    }
}
