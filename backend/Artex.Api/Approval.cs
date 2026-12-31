using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;

// Turns the drafts of a batch into real tasks. The drafts themselves stay as they were approved.
static class Approval
{
    // The caller holds the lock on the project and saves everything at once.
    public static async Task Apply(ArtexDbContext db, DraftBatch batch, Guid userId, CancellationToken cancel)
    {
        var now = DateTime.UtcNow;
        batch.ApprovedById = userId;
        batch.ApprovedAt = now;
        var drafts = await db.DraftTasks.Include(t => t.Links).Where(t => t.BatchId == batch.Id).OrderBy(t => t.SourceLine).ThenBy(t => t.Id).ToDictionaryAsync(t => t.Id, cancel);
        var created = drafts.Values.Where(t => t.DuplicateChoice is null or DuplicateChoice.KeepBoth).Select((t, i) => (DraftId: t.Id, Task: new TaskItem
        {
            // Tasks are listed by ID. A millisecond apart, they keep the order of the document.
            Id = Guid.CreateVersion7(now.AddMilliseconds(i)),
            ProjectId = batch.ProjectId,
            Title = t.Title,
            Description = t.Description,
            EstimateHours = t.EstimateHours,
            Deadline = t.Deadline,
            Priority = t.Priority,
            Difficulty = t.Difficulty,
            CreatedById = userId,
            CreatedAt = now,
        })).ToDictionary(c => c.DraftId, c => c.Task);

        // The task that a draft becomes: a new one, the existing one, or none when the draft is dropped.
        Guid? TaskOf(Guid draftId) => created.TryGetValue(draftId, out var task) ? task.Id
            : drafts[draftId].DuplicateChoice == DuplicateChoice.UseExistingTask ? drafts[draftId].LooksLikeTaskId : null;

        foreach (var (draftId, task) in created)
        {
            // What is under a dropped draft moves up, as when a draft is removed.
            for (var above = drafts[draftId].ParentId; task.ParentId is null && above is { } id; above = drafts[id].ParentId) task.ParentId = TaskOf(id);
        }
        db.AddRange(created.Values);

        db.AddRange(drafts.Values.Where(t => t.SourceLine is not null && TaskOf(t.Id) is not null)
            .Select(t => new TaskSource { TaskId = TaskOf(t.Id)!.Value, DocumentVersionId = batch.DocumentVersionId, Line = t.SourceLine!.Value })
            // Two drafts from one line can use the same existing task.
            .DistinctBy(s => (s.TaskId, s.Line)));

        var links = drafts.Values.SelectMany(t => t.Links).Where(l => TaskOf(l.FromDraftId) is not null && TaskOf(l.ToDraftId) is not null)
            .Select(l => (TaskOf(l.FromDraftId)!.Value, TaskOf(l.ToDraftId)!.Value, l.Type))
            .Concat(drafts.Values.Where(t => t.DuplicateChoice == DuplicateChoice.KeepBoth).Select(t => (created[t.Id].Id, t.LooksLikeTaskId!.Value, LinkType.RelatedTo)));
        // The existing tasks have links of their own, which these must fit in with.
        var there = await db.TaskLinks.Where(l => l.FromTask!.ProjectId == batch.ProjectId).Select(l => new { l.FromTaskId, l.ToTaskId, l.Type }).ToListAsync(cancel);
        db.AddRange(Drafting.Fit(there.Select(l => (l.FromTaskId, l.ToTaskId, l.Type)), links)
            .Select(l => new TaskLink { FromTaskId = l.From, ToTaskId = l.To, Type = l.Type }));
    }
}
