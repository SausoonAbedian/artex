using System.ComponentModel.DataAnnotations;
using Artex.Api.Data;

public record DuplicateAnswer(List<DuplicateMatch> Matches);

public record DuplicateMatch(
    int Draft, int Task,
    [property: EnumDataType(typeof(MatchCertainty))] MatchCertainty Certainty,
    [property: Required, PlainText, StringLength(500)] string Reason);

public record TitleInTree(Guid Id, Guid? ParentId, string Title);
public record NumberedTitle(int Number, int? Parent, string Title);
public record Duplicate(Guid DraftId, Guid TaskId, MatchCertainty Certainty, string Reason);

static class Duplicates
{
    // The AI gets the place in the list, from 1, and never an ID: so it cannot name a task of another project.
    public static List<NumberedTitle> Number(List<TitleInTree> items)
    {
        var numbers = items.Index().ToDictionary(i => i.Item.Id, i => i.Index + 1);
        return [.. items.Select(i => new NumberedTitle(numbers[i.Id], i.ParentId is { } parent ? numbers[parent] : null, i.Title))];
    }

    // Checks the whole answer before anything of it is saved.
    public static List<Duplicate> Check(DuplicateAnswer answer, List<TitleInTree> drafts, List<TitleInTree> tasks)
    {
        if (answer.Matches.Any(m => m is null || !Validator.TryValidateObject(m, new(m), null, validateAllProperties: true))) throw Ai.Unusable("a field is empty, too long or out of range");
        if (answer.Matches.Any(m => m.Draft < 1 || m.Draft > drafts.Count || m.Task < 1 || m.Task > tasks.Count)) throw Ai.Unusable("a match names a draft or a task that does not exist");
        // A draft that is named twice is no reason to pay again: the surest match counts.
        return [.. answer.Matches.OrderBy(m => m.Certainty).DistinctBy(m => m.Draft)
            .Select(m => new Duplicate(drafts[m.Draft - 1].Id, tasks[m.Task - 1].Id, m.Certainty, m.Reason))];
    }
}
