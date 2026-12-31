using Anthropic.Exceptions;
using Artex.Api.Data;
using Artex.Api.Documents;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;

/// <summary>The job cannot be done. The message is for the user and safe to log: it never quotes the document or the AI.</summary>
public class JobException(string message, bool tryAgain = false) : Exception(message)
{
    public bool TryAgain => tryAgain;
}

// shortcut: one job at a time in each copy of the API; start more loops when jobs wait too long.
public class JobWorker(IServiceScopeFactory scopes, ILogger<JobWorker> log) : BackgroundService
{
    public static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(20);
    // The wait before the second and the third try.
    static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1)];
    public const string Interrupted = "Artex was restarted while it worked on this document.";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (true)
        {
            var pause = TimeSpan.FromSeconds(2);
            try
            {
                if (await RunNext(stop)) continue;
            }
            // Without this, one lost database connection would stop the whole API.
            catch (Exception e)
            {
                if (!stop.IsCancellationRequested) log.LogError(e, "The AI job queue cannot be reached");
                pause = TimeSpan.FromSeconds(30);
            }
            await Task.Delay(pause, stop);
        }
    }

    // False when no job is waiting.
    public async Task<bool> RunNext(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<JobQueue>();
        if (await queue.Take(stop) is not { } job) return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeLimit);
        try
        {
            await Run(scope.ServiceProvider, queue, job, limit.Token);
        }
        catch (Exception e)
        {
            var error = stop.IsCancellationRequested ? Interrupted : e switch
            {
                DocumentTextException or JobException => e.Message,
                AnthropicException => "The AI service could not be reached or refused the call.",
                _ => "Something went wrong while Artex worked on this document.",
            };
            // Not the exception's own message: it could quote the document.
            log.LogWarning("AI job {JobId} failed on try {Try}: {Error} {Type}\n{StackTrace}", job.Id, job.Tries, error, e.GetType().Name, e.StackTrace);
            // The same file or a missing key fails the same way each time. A restart must not pay for the call again by itself.
            var again = job.Tries <= Waits.Length && !stop.IsCancellationRequested && e is not (DocumentTextException or JobException { TryAgain: false });
            // Also when the app is stopping: a job left as running would look alive.
            await (again ? queue.TryLater(job, Waits[job.Tries - 1], CancellationToken.None) : queue.Finish(job, error, CancellationToken.None));
        }
        return true;
    }

    static async Task Run(IServiceProvider services, JobQueue queue, Job job, CancellationToken cancel)
    {
        var db = services.GetRequiredService<ArtexDbContext>();
        var version = await db.DocumentVersions.Include(v => v.Document!.Project).SingleOrDefaultAsync(v => v.Id == job.DocumentVersionId, cancel)
            ?? throw new JobException("The project was deleted.");
        // An earlier try may have saved the drafts already. They are paid for, so only the duplicate check is left.
        if (job.DraftId is { } draftId && !job.IsRedone && !await Redo(services, queue, job, version, draftId, cancel)) return;
        // Not tracked: after a redo, the drafts that it replaced would still be in the list.
        var batch = await db.DraftBatches.AsNoTracking().Include(b => b.Tasks).SingleOrDefaultAsync(b => b.DocumentVersionId == version.Id, cancel)
            ?? await Draft(services, queue, job, version, cancel);
        var matches = batch is null ? [] : await FindDuplicates(services, batch, cancel);

        // From here on nothing cancels: the answer is paid for. The job and what it found are saved together or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        // Without this, a person who edits the drafts at this moment could make the save fail, and the answer would be lost.
        if (batch is not null) await Drafts.LockProject(db, batch.Id, CancellationToken.None);
        if (!await queue.Finish(job, null, CancellationToken.None)) return;
        if (batch is not null)
        {
            foreach (var (id, taskId, certainty, reason) in matches)
            {
                // A mark from an earlier check stays, together with what a person chose for it.
                await db.DraftTasks.Where(t => t.Id == id && t.LooksLikeTaskId == null).ExecuteUpdateAsync(set => set
                    .SetProperty(t => t.LooksLikeTaskId, taskId)
                    .SetProperty(t => t.MatchCertainty, certainty)
                    .SetProperty(t => t.MatchReason, reason), CancellationToken.None);
            }
            await db.DraftBatches.Where(b => b.Id == batch.Id).ExecuteUpdateAsync(set => set.SetProperty(b => b.DuplicatesChecked, true), CancellationToken.None);
        }
        await transaction.CommitAsync(CancellationToken.None);
    }

    static async Task<string> ReadText(IServiceProvider services, DocumentVersion version, CancellationToken cancel)
    {
        await using var file = await DocumentEndpoints.Blob(services.GetRequiredService<BlobContainerClient>(), version.Id).OpenReadAsync(cancellationToken: cancel);
        var text = await DocumentText.ExtractAsync(file, version.FileType, cancel);
        if (text.Length > Ai.MaxCharacters) throw new JobException($"The document is too long for the AI: it has more than {Ai.MaxCharacters} characters of text.");
        return text;
    }

    // Null when there is nothing to draft, or when the job is no longer this worker's.
    static async Task<DraftBatch?> Draft(IServiceProvider services, JobQueue queue, Job job, DocumentVersion version, CancellationToken cancel)
    {
        var text = await ReadText(services, version, cancel);
        var db = services.GetRequiredService<ArtexDbContext>();
        var ai = services.GetRequiredService<Ai>();
        if (job.HasRequirements is null)
        {
            job.HasRequirements = await ai.HasRequirements(text, cancel);
            await db.AiJobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(set => set.SetProperty(j => j.HasRequirements, job.HasRequirements), CancellationToken.None);
        }
        if (!job.HasRequirements.Value) return null;
        var project = version.Document!.Project!;
        var batch = Drafting.ToBatch(await ai.Draft(text, project, cancel), project, version.Id, Lines(text));

        // Nothing cancels here either.
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        if (!await queue.IsStillMine(job, CancellationToken.None)) return null;
        db.Add(batch);
        await db.SaveWithHistory(job.CreatedById, CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return batch;
    }

    static int Lines(string text) => text.Count(c => c == '\n');

    // False when the job is no longer this worker's.
    static async Task<bool> Redo(IServiceProvider services, JobQueue queue, Job job, DocumentVersion version, Guid draftId, CancellationToken cancel)
    {
        const string gone = "The draft to redo was removed.";
        var db = services.GetRequiredService<ArtexDbContext>();
        var drafts = db.DraftTasks.Include(t => t.Links).Where(t => t.Batch!.DocumentVersionId == version.Id).OrderBy(t => t.SourceLine).ThenBy(t => t.Id);
        var sent = PartUnder(await drafts.AsNoTracking().ToListAsync(cancel), draftId) ?? throw new JobException(gone);
        var text = await ReadText(services, version, cancel);
        var project = version.Document!.Project!;
        var answer = await services.GetRequiredService<Ai>().Redo(text, sent, job.Note!, project, cancel);

        // Nothing cancels here either.
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        await Drafts.LockProject(db, sent[0].BatchId, CancellationToken.None);
        if (!await queue.IsStillMine(job, CancellationToken.None)) return false;
        var all = await drafts.ToListAsync(CancellationToken.None);
        var part = PartUnder(all, draftId) ?? throw new JobException(gone);
        var top = part[0];
        // A person can work on the drafts while the AI is busy: what the AI did not see stays, under the top of the part.
        var replaced = part.Skip(1).Where(t => sent.Exists(s => s.Id == t.Id)).Select(t => t.Id).ToHashSet();
        foreach (var draft in part.Skip(1))
        {
            if (replaced.Contains(draft.Id)) draft.DeletedAt = DateTime.UtcNow;
            else if (replaced.Contains(draft.ParentId!.Value)) draft.ParentId = top.Id;
        }
        // A link from a replaced draft to one that stays goes to the top of the part, so that no order gets lost.
        Guid Now(Guid id) => replaced.Contains(id) ? top.Id : id;
        var links = all.SelectMany(t => t.Links).ToLookup(l => replaced.Contains(l.FromDraftId) || replaced.Contains(l.ToDraftId), l => (l.FromDraftId, l.ToDraftId, l.Type));
        db.AddRange(Drafting.Fit(links[false], links[true].Select(l => (Now(l.FromDraftId), Now(l.ToDraftId), l.Type)))
            .Select(l => new DraftLink { FromDraftId = l.From, ToDraftId = l.To, Type = l.Type }));

        // The duplicate check comes again for what is new.
        top.LooksLikeTaskId = null;
        top.MatchCertainty = null;
        top.MatchReason = null;
        top.DuplicateChoice = null;
        var redone = Drafting.ToDrafts(answer, project, Lines(text), top);
        foreach (var draft in redone) draft.BatchId = top.BatchId;
        db.AddRange(redone);
        await db.SaveWithHistory(job.CreatedById, CancellationToken.None);
        await db.DraftBatches.Where(b => b.Id == top.BatchId).ExecuteUpdateAsync(set => set.SetProperty(b => b.DuplicatesChecked, false), CancellationToken.None);
        await db.AiJobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(set => set.SetProperty(j => j.IsRedone, true), CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    // The draft itself comes first. Null when it is not there.
    static List<DraftTask>? PartUnder(List<DraftTask> drafts, Guid id)
    {
        if (drafts.Find(t => t.Id == id) is not { } top) return null;
        var children = drafts.ToLookup(t => t.ParentId);
        List<DraftTask> part = [top];
        for (var i = 0; i < part.Count; i++) part.AddRange(children[part[i].Id]);
        return part;
    }

    static async Task<List<Duplicate>> FindDuplicates(IServiceProvider services, DraftBatch batch, CancellationToken cancel)
    {
        var tasks = await services.GetRequiredService<ArtexDbContext>().Tasks.Where(t => t.ProjectId == batch.ProjectId)
            .OrderBy(t => t.Id).Select(t => new TitleInTree(t.Id, t.ParentId, t.Title)).ToListAsync(cancel);
        // Nothing to compare, nothing to pay.
        if (batch.DuplicatesChecked || tasks.Count == 0 || batch.Tasks.Count == 0) return [];
        var drafts = batch.Tasks.OrderBy(t => t.SourceLine).ThenBy(t => t.Id).Select(t => new TitleInTree(t.Id, t.ParentId, t.Title)).ToList();
        return Duplicates.Check(await services.GetRequiredService<Ai>().FindDuplicates(Duplicates.Number(drafts), Duplicates.Number(tasks), cancel), drafts, tasks);
    }
}
