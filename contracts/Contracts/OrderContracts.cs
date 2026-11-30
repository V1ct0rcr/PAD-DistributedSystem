namespace Contracts;

public sealed record OrderCreatedMessage(
    string MessageId,
    DateTimeOffset Timestamp,
    string CorrelationId,
    string SchemaVersion,
    int OrderId,
    string Product,
    int Quantity,
    int SequenceNumber);

public sealed record CreateOrderRequest(string Product, int Quantity);
public sealed record UpdateOrderRequest(string Product, int Quantity);
public sealed record OrderResponse(int Id, string Product, int Quantity, DateTimeOffset CreatedAt, string SchemaVersion = "1.0");
public sealed record PublishOrderRequest(int OrderId, string Product, int Quantity, int SequenceNumber = 1);
public sealed record RemoteOrderRequest(string Product, int Quantity, bool SimulateLostResponse = false);
