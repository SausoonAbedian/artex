using System.Text.Json.Serialization;

namespace Artex.Api.Data;

[JsonConverter(typeof(JsonStringEnumConverter<AiJob>))]
public enum AiJob { RequirementsCheck, Drafting }

public class AiSetting
{
    public required AiJob Job { get; init; }
    public required Guid ModelId { get; set; }
}
