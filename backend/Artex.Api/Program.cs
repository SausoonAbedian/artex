using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
// In Development a bad request throws by default, and the logged exception quotes the value the client sent.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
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

app.MapGet("/", () => "Hello World!");

app.Run();
