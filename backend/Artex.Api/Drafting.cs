using System.ComponentModel.DataAnnotations;
using Artex.Api.Data;

public record DraftAnswer(List<DraftedTask> Tasks);

// The same limits as for a task that is made by hand.
public record DraftedTask(
    int Number, int? Parent,
    [property: Required, PlainText, StringLength(200)] string Title,
    [property: PlainText(AllowBlank = true), StringLength(20_000)] string Description,
    int Line, List<int> BlockedBy, List<int> RelatedTo,
    [property: Range(0, 100_000)] decimal? EstimateHours = null,
    DateOnly? Deadline = null,
    [property: EnumDataType(typeof(Priority))] Priority? Priority = null,
    [property: EnumDataType(typeof(Difficulty))] Difficulty? Difficulty = null);

// Checks the whole answer before anything of it is saved: a document can talk the AI into any answer.
static class Drafting
{
    public const int MaxTasks = 300, MaxDepth = 10, MaxLinks = 1_000;

    public static DraftBatch ToBatch(DraftAnswer answer, Project project, Guid documentVersionId, int lines)
    {
        var tasks = answer.Tasks;
        if (tasks.Count is 0 or > MaxTasks) throw Ai.Unusable($"it must have 1 to {MaxTasks} tasks");
        if (tasks.Any(t => t is null || !Validator.TryValidateObject(t, new(t), null, validateAllProperties: true))) throw Ai.Unusable("a field is empty, too long or out of range");
        if (tasks.Any(t => t.Line < 1 || t.Line > lines)) throw Ai.Unusable("a task points to a line that is not in the document");
        if (tasks.DistinctBy(t => t.Number).Count() < tasks.Count) throw Ai.Unusable("two tasks have the same number");
        var byNumber = tasks.ToDictionary(t => t.Number);
        foreach (var task in tasks)
        {
            var depth = 1;
            for (var above = task.Parent; above is { } number; above = byNumber[number].Parent)
            {
                if (!byNumber.ContainsKey(number)) throw Ai.Unusable("a parent does not exist");
                // A task under itself ends here too.
                if (++depth > MaxDepth) throw Ai.Unusable($"the tree is deeper than {MaxDepth} levels or goes in a circle");
            }
        }

        var links = tasks.SelectMany(t => t.BlockedBy.Select(other => (From: t.Number, To: other, Type: LinkType.BlockedBy))
            // The AI may name a loose link on both tasks: it is still one link.
            .Concat(t.RelatedTo.Select(other => (From: Math.Min(t.Number, other), To: Math.Max(t.Number, other), Type: LinkType.RelatedTo)))).Distinct().ToList();
        if (links.Count > MaxLinks) throw Ai.Unusable($"it has more than {MaxLinks} links");
        if (links.Any(l => l.From == l.To || !byNumber.ContainsKey(l.From) || !byNumber.ContainsKey(l.To))) throw Ai.Unusable("a link goes to the same task or to one that does not exist");
        var waiting = links.Where(l => l.Type == LinkType.BlockedBy).ToLookup(l => l.From, l => l.To);
        var open = byNumber.Keys.ToHashSet();
        // Takes out what waits for nothing, again and again. What is left waits in a circle.
        while (open.Where(n => !waiting[n].Any(open.Contains)).ToList() is { Count: > 0 } free) open.ExceptWith(free);
        if (open.Count > 0) throw Ai.Unusable("tasks block each other in a circle");

        var drafts = tasks.ToDictionary(t => t.Number, t => new DraftTask
        {
            Title = t.Title,
            Description = t.Description,
            SourceLine = t.Line,
            EstimateHours = project.EstimateOn ? t.EstimateHours : null,
            Deadline = project.DeadlineOn ? t.Deadline : null,
            Priority = project.PriorityOn ? t.Priority : null,
            Difficulty = project.DifficultyOn ? t.Difficulty : null,
        });
        foreach (var task in tasks) drafts[task.Number].Parent = task.Parent is { } parent ? drafts[parent] : null;
        foreach (var (from, to, type) in links) drafts[from].Links.Add(new() { ToDraft = drafts[to], Type = type });
        return new() { ProjectId = project.Id, DocumentVersionId = documentVersionId, CreatedAt = DateTime.UtcNow, Tasks = [.. drafts.Values] };
    }
}
