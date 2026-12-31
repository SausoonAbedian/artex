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
public static class Drafting
{
    public const int MaxTasks = 300, MaxDepth = 10, MaxLinks = 1_000;

    public static DraftBatch ToBatch(DraftAnswer answer, Project project, Guid documentVersionId, int lines) =>
        new() { ProjectId = project.Id, DocumentVersionId = documentVersionId, CreatedAt = DateTime.UtcNow, Tasks = ToDrafts(answer, project, lines) };

    // For a redo, the top task of the answer goes into the draft that is there. The list holds only the new drafts.
    public static List<DraftTask> ToDrafts(DraftAnswer answer, Project project, int lines, DraftTask? top = null)
    {
        var tasks = answer.Tasks;
        if (tasks.Count is 0 or > MaxTasks) throw Ai.Unusable($"it must have 1 to {MaxTasks} tasks");
        if (tasks.Any(t => t is null || !Validator.TryValidateObject(t, new(t), null, validateAllProperties: true))) throw Ai.Unusable("a field is empty, too long or out of range");
        if (tasks.Any(t => t.Line < 1 || t.Line > lines)) throw Ai.Unusable("a task points to a line that is not in the document");
        if (tasks.DistinctBy(t => t.Number).Count() < tasks.Count) throw Ai.Unusable("two tasks have the same number");
        if (top is not null && tasks.Count(t => t.Parent is null) != 1) throw Ai.Unusable("it must have one top task");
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

        var drafts = tasks.ToDictionary(t => t.Number, t =>
        {
            var draft = t.Parent is null && top is not null ? top : new DraftTask { Title = "", Description = "", SourceLine = t.Line };
            draft.Title = t.Title;
            draft.Description = t.Description;
            if (project.EstimateOn) draft.EstimateHours = t.EstimateHours;
            if (project.DeadlineOn) draft.Deadline = t.Deadline;
            if (project.PriorityOn) draft.Priority = t.Priority;
            if (project.DifficultyOn) draft.Difficulty = t.Difficulty;
            return draft;
        });
        foreach (var task in tasks) if (task.Parent is { } parent) drafts[task.Number].Parent = drafts[parent];
        foreach (var (from, to, type) in links) drafts[from].Links.Add(new() { ToDraft = drafts[to], Type = type });
        return [.. drafts.Values.Where(d => d != top)];
    }

    // The wanted links that can go beside the ones that are there. One that would make tasks wait in a circle becomes a loose link.
    public static List<(Guid From, Guid To, LinkType Type)> Fit(IEnumerable<(Guid From, Guid To, LinkType Type)> there, IEnumerable<(Guid From, Guid To, LinkType Type)> wanted)
    {
        var all = there.ToHashSet();
        var waiting = all.Where(l => l.Type == LinkType.BlockedBy).GroupBy(l => l.From).ToDictionary(g => g.Key, g => g.Select(l => l.To).ToList());
        var added = new List<(Guid, Guid, LinkType)>();
        foreach (var (from, to, wantedType) in wanted)
        {
            var type = wantedType == LinkType.BlockedBy && WaitsFor(to, from) ? LinkType.RelatedTo : wantedType;
            if (from == to || all.Contains((from, to, type)) || (type == LinkType.RelatedTo && all.Contains((to, from, type)))) continue;
            all.Add((from, to, type));
            added.Add((from, to, type));
            if (type != LinkType.BlockedBy) continue;
            if (!waiting.TryGetValue(from, out var blockers)) waiting[from] = blockers = [];
            blockers.Add(to);
        }
        return added;

        bool WaitsFor(Guid task, Guid blocker)
        {
            HashSet<Guid> seen = [task];
            var next = new Queue<Guid>(seen);
            while (next.TryDequeue(out var id))
            {
                if (id == blocker) return true;
                foreach (var above in waiting.GetValueOrDefault(id, [])) if (seen.Add(above)) next.Enqueue(above);
            }
            return false;
        }
    }
}
