using System.Linq.Expressions;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

public record JobView(
    Guid Id, Guid DocumentVersionId, JobStatus Status, string? Error, int Tries, bool? HasRequirements, Guid? DraftBatchId,
    UserRef CreatedBy, DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt);

static class Jobs
{
    static readonly Expression<Func<Job, JobView>> View = j => new(
        j.Id, j.DocumentVersionId, j.Status, j.Error, j.Tries, j.HasRequirements, j.DocumentVersion!.DraftBatch == null ? null : j.DocumentVersion.DraftBatch.Id,
        new(j.CreatedBy!.ArkosUserId, j.CreatedBy.DisplayName), j.CreatedAt, j.StartedAt, j.FinishedAt);

    public static void MapJobs(this IEndpointRouteBuilder api)
    {
        api.MapGet("/jobs/{id:guid}", async Task<Results<Ok<JobView>, NotFound>> (Guid id, ArtexDbContext db, CancellationToken cancel) =>
            await db.AiJobs.Where(j => j.Id == id).Select(View).SingleOrDefaultAsync(cancel) is { } job ? TypedResults.Ok(job) : TypedResults.NotFound());

        // "Try again": the job gets three new tries. What the AI already answered stays.
        api.MapPost("/jobs/{id:guid}/retry", async Task<Results<Ok<JobView>, NotFound, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            // A second click waits here and then finds the job no longer failed.
            var job = await db.AiJobs.FromSql($"""SELECT * FROM "AiJobs" WHERE "Id" = {id} FOR NO KEY UPDATE""").SingleOrDefaultAsync(cancel);
            if (job is null) return TypedResults.NotFound();
            if (job.Status != JobStatus.Failed) return TypedResults.Problem("Only a failed job can be tried again.", statusCode: 409);
            job.Status = JobStatus.Waiting;
            job.Error = null;
            job.Tries = 0;
            job.NextTryAt = job.StartedAt = job.FinishedAt = null;
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await db.AiJobs.Where(j => j.Id == id).Select(View).SingleAsync(cancel));
        }).ProducesProblem(409);
    }
}
