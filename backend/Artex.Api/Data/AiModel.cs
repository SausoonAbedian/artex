namespace Artex.Api.Data;

public class AiModel
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Name { get; init; }
}
