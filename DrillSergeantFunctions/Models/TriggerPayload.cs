using System.Text.Json.Serialization;

namespace DrillSergeantFunctions.Models
{
    public record TriggerMetadata(
        [property: JsonPropertyName("days_since_last_run")] int DaysSinceLastRun,
        [property: JsonPropertyName("scout_data_included")] bool ScoutDataIncluded
    );

    public record TriggerPayload(
        [property: JsonPropertyName("trigger_type")] string TriggerType,
        [property: JsonPropertyName("timestamp")] string Timestamp,
        [property: JsonPropertyName("metadata")] TriggerMetadata? Metadata,
        [property: JsonPropertyName("handoff_document")] string? HandoffDocument,
        [property: JsonPropertyName("user_message")] string? UserMessage,
        [property: JsonPropertyName("preferred_provider")] string PreferredProvider
    );
}
