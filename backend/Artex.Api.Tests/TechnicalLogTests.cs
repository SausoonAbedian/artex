using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Artex.Api.Tests;

public class TechnicalLogTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Unhandled_error_is_logged_and_not_leaked(string environment)
    {
        var (status, body, log) = await Get(environment, "/test/throw/path-secret?token=query-secret");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.DoesNotContain("error-detail", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.Contains("System.InvalidOperationException: error-detail", log);
        Assert.DoesNotContain("-secret", log);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Slow_request_is_logged_without_client_values(string environment)
    {
        var (_, _, log) = await Get(environment, "/test/slow/path-secret?token=query-secret");

        Assert.Contains("Slow request: GET /test/slow/{id} took", log);
        Assert.DoesNotContain("-secret", log);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Rejected_query_value_is_not_logged(string environment)
    {
        var (status, _, log) = await Get(environment, "/test/number?value=query-secret");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.DoesNotContain("-secret", log);
    }

    // Reads the real console output, so the log levels in appsettings are tested too.
    private static async Task<(HttpStatusCode Status, string Body, string Log)> Get(string environment, string url)
    {
        var original = Console.Out;
        var log = new StringWriter();
        Console.SetOut(log);
        try
        {
            HttpStatusCode status;
            string body;
            await using (var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
                .UseEnvironment(environment)
                .ConfigureTestServices(services => services
                    .AddSingleton<IStartupFilter, TestEndpoints>()
                    // The test addresses need no token; LoginTests cover that the app asks for one.
                    .Configure<AuthorizationOptions>(options => options.FallbackPolicy = null))))
            {
                var client = factory.CreateClient();
                client.DefaultRequestHeaders.Add("Authorization", "Bearer header-secret");
                var response = await client.GetAsync(url);
                status = response.StatusCode;
                body = await response.Content.ReadAsStringAsync();
            } // Disposing the app flushes the console logger.
            return (status, body, log.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private class TestEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseRouting();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapGet("/test/throw/{id}", string (string id) => throw new InvalidOperationException("error-detail"));
                endpoints.MapGet("/test/slow/{id}", (string id) => Task.Delay(1100));
                endpoints.MapGet("/test/number", (int value) => value);
            });
        };
    }
}
