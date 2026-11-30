using System.Text.Json.Serialization;

namespace Contracts;

public sealed record OrderCreatedMessage(
    [property: JsonPropertyName("messageId")] string MessageId,
    [property: JsonPropertyName("correlationId")] string CorrelationId,
    [property: JsonPropertyName("messageType")] string MessageType,
    [property: JsonPropertyName("schemaVersion")] string SchemaVersion,
    [property: JsonPropertyName("occurredAt")] DateTimeOffset OccurredAt,
    [property: JsonPropertyName("orderId")] int OrderId,
    [property: JsonPropertyName("product")] string Product,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("sequenceNumber")] int SequenceNumber);

public sealed record CreateOrderRequest(string Product, int Quantity);
public sealed record UpdateOrderRequest(string Product, int Quantity);
public sealed record OrderResponse(int Id, string Product, int Quantity, DateTimeOffset CreatedAt, string SchemaVersion = "1.0");
public sealed record PublishOrderRequest(int OrderId, string Product, int Quantity, int SequenceNumber = 1);
public sealed record RemoteOrderRequest(string Product, int Quantity, bool SimulateLostResponse = false);
