using System.ComponentModel.DataAnnotations;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

static class AiEndpoints
{
    // The name goes to the Anthropic API as it is, so only the form of its model IDs is let in.
    public record NewAiModel([Required, StringLength(100), RegularExpression("claude-[a-z0-9-]+")] string Name);
    public record AiSettingChange(Guid ModelId);

    public static void MapAiEndpoints(this WebApplication app)
    {
        app.MapGet("/ai-models", (ArtexDbContext db, [Range(1, 1_000_000)] int page = 1, [Range(1, 100)] int pageSize = 50) =>
            db.AiModels.OrderBy(m => m.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync());

        app.MapPost("/ai-models", async Task<Results<Created<AiModel>, ProblemHttpResult>> (NewAiModel body, ArtexDbContext db) =>
        {
            var model = new AiModel { Name = body.Name };
            db.Add(model);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return TypedResults.Problem("This model is already in the list.", statusCode: 409);
            }
            return TypedResults.Created($"/ai-models/{model.Id}", model);
        }).ProducesProblem(409);

        // Delete and settings change both rely on the foreign key, so neither can slip past the other.
        app.MapDelete("/ai-models/{id}", async Task<Results<NoContent, NotFound, ProblemHttpResult>> (Guid id, ArtexDbContext db) =>
        {
            try
            {
                return await db.AiModels.Where(m => m.Id == id).ExecuteDeleteAsync() == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
            }
            catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation)
            {
                return TypedResults.Problem("A job uses this model.", statusCode: 409);
            }
        }).ProducesProblem(409);

        app.MapGet("/ai-settings", (ArtexDbContext db, [Range(1, 1_000_000)] int page = 1, [Range(1, 100)] int pageSize = 50) =>
            db.AiSettings.OrderBy(s => s.Job).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync());

        app.MapPut("/ai-settings/{job}", async Task<Results<NoContent, NotFound, ProblemHttpResult>> (AiJob job, AiSettingChange body, ArtexDbContext db) =>
        {
            try
            {
                return await db.AiSettings.Where(s => s.Job == job).ExecuteUpdateAsync(s => s.SetProperty(x => x.ModelId, body.ModelId)) == 0
                    ? TypedResults.NotFound() : TypedResults.NoContent();
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return TypedResults.Problem("This model is not in the list.", statusCode: 400);
            }
        }).ProducesProblem(400);
    }
}
