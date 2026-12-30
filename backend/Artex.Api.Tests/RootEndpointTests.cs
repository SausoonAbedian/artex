using Microsoft.AspNetCore.Mvc.Testing;

namespace Artex.Api.Tests;

public class RootEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Root_returns_hello_world()
    {
        var body = await factory.CreateClient().GetStringAsync("/");

        Assert.Equal("Hello World!", body);
    }
}
