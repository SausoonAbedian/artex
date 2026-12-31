using System.Linq.Expressions;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

public record JobView(
    Guid Id, Guid DocumentVersionId, Guid? DraftId, JobStatus Status, string? Error, int Tries, bool? HasRequirements, Guid? DraftBatchId,
    UserRef CreatedBy, DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt);

static class Jobs
{
    static readonly Expression<Func<Job, JobView>> View = j => new(
        j.Id, j.DocumentVersionId, j.DraftId, j.Status, j.Error, j.Tries, j.HasRequirements, j.DocumentVersion!.DraftBatch == null ? null : j.DocumentVersion.DraftBatch.Id,
        new(j.CreatedBy!.ArkosUserId, j.CreatedBy.DisplayName), j.CreatedAt, j.StartedAt, j.FinishedAt);

    public static Task<JobView> Find(ArtexDbContext db, Guid id, CancellationToken cancel) => db.AiJobs.Where(j => j.Id == id).Select(View).SingleAsync(cancel);

    // Saves a job that waits. False when another job is still at work on the same file.
    public static async Task<bool> Queue(ArtexDbContext db, ClaimsPrincipal user, CancellationToken cancel)
    {
        try
        {
            await db.SaveWithHistory(user.Id(), cancel);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    public static ProblemHttpResult Busy() => TypedResults.Problem("The AI is still working on these drafts.", statusCode: 409);

    public static void MapJobs(this IEndpointRouteBuilder api)
    {
        api.MapGet("/jobs/{id:guid}", async Task<Results<Ok<JobView>, NotFound>> (Guid id, ArtexDbContext db, CancellationToken cancel) =>
            await db.AiJobs.Where(j => j.Id == id).Select(View).SingleOrDefaultAsync(cancel) is { } job ? TypedResults.Ok(job) : TypedResults.NotFound());

        // "Try again": the job gets three new tries. What the AI already answered stays.
        api.MapPost("/jobs/{id:guid}/retry", async Task<Results<Ok<JobView>, NotFound, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            // First the drafts, as when they are approved: nothing may work on them after that.
            if (await db.AiJobs.Where(j => j.Id == id).Select(j => (Guid?)j.DocumentVersion!.DraftBatch!.Id).SingleOrDefaultAsync(cancel) is { } batchId)
            {
                await Drafts.LockProject(db, batchId, cancel);
                if (await Drafts.IsApproved(db, batchId, cancel)) return Drafts.Approved();
            }
            // A second click waits here and then finds the job no longer failed.
            var job = await db.AiJobs.FromSql($"""SELECT * FROM "AiJobs" WHERE "Id" = {id} FOR NO KEY UPDATE""").SingleOrDefaultAsync(cancel);
            if (job is null) return TypedResults.NotFound();
            if (job.Status != JobStatus.Failed) return TypedResults.Problem("Only a failed job can be tried again.", statusCode: 409);
            job.Status = JobStatus.Waiting;
            job.Error = null;
            job.Tries = 0;
            job.NextTryAt = job.StartedAt = job.FinishedAt = null;
            if (!await Queue(db, user, cancel)) return Busy();
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await Find(db, id, cancel));
        }).ProducesProblem(409);
    }
}
