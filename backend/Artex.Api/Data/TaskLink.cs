using System.Text.Json.Serialization;

namespace Artex.Api.Data;

// Saved as numbers: add a new value only at the end.
[JsonConverter(typeof(JsonStringEnumConverter<LinkType>))]
public enum LinkType { BlockedBy, RelatedTo }

// What a link looks like from one of its two tasks.
[JsonConverter(typeof(JsonStringEnumConverter<LinkSide>))]
public enum LinkSide { BlockedBy, Blocks, RelatedTo }

// "From" is blocked by "to". A related link has no order, so there it does not matter which is which.
public class TaskLink
{
    public Guid Id { get; init; }
    public required Guid FromTaskId { get; init; }
    public TaskItem? FromTask { get; init; }
    public required Guid ToTaskId { get; init; }
    public TaskItem? ToTask { get; init; }
    public required LinkType Type { get; init; }

    public LinkSide SideOf(Guid taskId) =>
        Type == LinkType.RelatedTo ? LinkSide.RelatedTo : taskId == FromTaskId ? LinkSide.BlockedBy : LinkSide.Blocks;
}
