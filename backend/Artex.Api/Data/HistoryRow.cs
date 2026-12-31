using System.Text.Json;

namespace Artex.Api.Data;

// Who did what. Rows are only added, never changed or deleted.
public class HistoryRow
{
    public Guid Id { get; init; }
    public required Guid UserId { get; init; }
    public User? User { get; init; }
    public required DateTime Time { get; init; }
    public required string ItemType { get; init; }
    public required Guid ItemId { get; init; }
    public required string Action { get; init; }

    // Only the fields that changed. A new item has no old value.
    public JsonElement? OldValue { get; init; }
    public required JsonElement NewValue { get; init; }
}
