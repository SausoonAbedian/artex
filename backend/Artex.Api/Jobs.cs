using System.Linq.Expressions;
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
    }
}
