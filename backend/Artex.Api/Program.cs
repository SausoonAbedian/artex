using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Off by choice: Scalar's toolbar with its advert, its AI chat and its telemetry.
    app.MapScalarApiReference(options => options.HideDeveloperTools().DisableAgent().DisableTelemetry());
}

app.MapGet("/", () => "Hello World!");

app.Run();
