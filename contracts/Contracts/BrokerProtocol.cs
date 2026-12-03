using System.Text.Json.Serialization;

namespace Contracts;

public sealed class BrokerFrame
{
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("topic")] public string? Topic { get; set; }
    [JsonPropertyName("subscriberId")] public string? SubscriberId { get; set; }
    [JsonPropertyName("deliveryId")] public string? DeliveryId { get; set; }
    [JsonPropertyName("messageId")] public string? MessageId { get; set; }
    [JsonPropertyName("correlationId")] public string? CorrelationId { get; set; }
    [JsonPropertyName("payload")] public string? Payload { get; set; }
    [JsonPropertyName("attempt")] public int? Attempt { get; set; }
    [JsonPropertyName("maxAttempts")] public int? MaxAttempts { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("schemaVersion")] public string SchemaVersion { get; set; } = "1.0";
    [JsonPropertyName("occurredAt")] public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}
