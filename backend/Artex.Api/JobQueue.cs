using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;

// The worker's only way to the queue, so that the queue can move out of the database later.
public class JobQueue(ArtexDbContext db)
{
    // Longer than a worker may take, so a job that runs this long has lost its worker.
    public static readonly TimeSpan LostAfter = JobWorker.TimeLimit + TimeSpan.FromMinutes(5);

    // Two workers can call this at once: each gets another job.
    public async Task<Job?> Take(CancellationToken cancel)
    {
        var now = DateTime.UtcNow;
        // Not started again by itself: its AI call may already be paid for.
        await Set(db.AiJobs.Where(j => j.Status == JobStatus.Running && j.StartedAt < now - LostAfter), JobWorker.Interrupted, cancel);
        return (await db.AiJobs.FromSql($"""
            UPDATE "AiJobs" SET "Status" = {(int)JobStatus.Running}, "StartedAt" = {now}, "Tries" = "Tries" + 1
            WHERE "Id" = (SELECT "Id" FROM "AiJobs" WHERE "Status" = {(int)JobStatus.Waiting} AND ("NextTryAt" IS NULL OR "NextTryAt" <= {now})
                ORDER BY "Id" LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING *
            """).IgnoreQueryFilters().AsNoTracking().ToListAsync(cancel)).SingleOrDefault();
    }

    // False when the job is no longer this worker's: then nothing it made may be saved.
    public async Task<bool> Finish(Job job, string? error, CancellationToken cancel) =>
        await Set(Mine(job), error, cancel) == 1;

    // The same question halfway the job. Inside a transaction the answer holds until the end of it.
    public async Task<bool> IsStillMine(Job job, CancellationToken cancel) =>
        await Mine(job).IgnoreQueryFilters().ExecuteUpdateAsync(set => set.SetProperty(j => j.Status, JobStatus.Running), cancel) == 1;

    public Task TryLater(Job job, TimeSpan wait, CancellationToken cancel) =>
        Mine(job).IgnoreQueryFilters().ExecuteUpdateAsync(set => set
            .SetProperty(j => j.Status, JobStatus.Waiting)
            .SetProperty(j => j.NextTryAt, DateTime.UtcNow + wait), cancel);

    IQueryable<Job> Mine(Job job) => db.AiJobs.Where(j => j.Id == job.Id && j.Status == JobStatus.Running && j.StartedAt == job.StartedAt);

    static Task<int> Set(IQueryable<Job> jobs, string? error, CancellationToken cancel) =>
        jobs.IgnoreQueryFilters().ExecuteUpdateAsync(set => set
            .SetProperty(j => j.Status, error is null ? JobStatus.Done : JobStatus.Failed)
            .SetProperty(j => j.Error, error)
            .SetProperty(j => j.FinishedAt, DateTime.UtcNow), cancel);
}
