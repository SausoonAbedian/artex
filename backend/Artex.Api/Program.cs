using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// Small pool: Arkos and Artex share the connection limit of one Azure server.
builder.Services.AddDbContext<ArtexDbContext>(options => options.UseNpgsql(
    new NpgsqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Artex")) { MaxPoolSize = 10 }.ConnectionString));

var app = builder.Build();

app.MapGet("/", () => "Hello World!");

app.Run();
