using System.Text.Json.Serialization;

namespace Contracts;

public sealed class OrderCreatedMessage
{
    public OrderCreatedMessage() {}
    public OrderCreatedMessage(string messageId,string correlationId,string messageType,string schemaVersion,DateTimeOffset occurredAt,int orderId,string product,int quantity,int sequenceNumber)
    {
        MessageId=messageId; CorrelationId=correlationId; MessageType=messageType; SchemaVersion=schemaVersion;
        OccurredAt=occurredAt; OrderId=orderId; Product=product; Quantity=quantity; SequenceNumber=sequenceNumber;
    }

    [JsonPropertyName("messageId")] public string MessageId { get; set; }=string.Empty;
    [JsonPropertyName("correlationId")] public string CorrelationId { get; set; }=string.Empty;
    [JsonPropertyName("messageType")] public string MessageType { get; set; }=string.Empty;
    [JsonPropertyName("schemaVersion")] public string SchemaVersion { get; set; }="1.0";
    [JsonPropertyName("occurredAt")] public DateTimeOffset OccurredAt { get; set; }
    [JsonPropertyName("orderId")] public int OrderId { get; set; }
    [JsonPropertyName("product")] public string Product { get; set; }=string.Empty;
    [JsonPropertyName("quantity")] public int Quantity { get; set; }
    [JsonPropertyName("sequenceNumber")] public int SequenceNumber { get; set; }
}

public sealed class CreateOrderRequest
{
    public CreateOrderRequest() {}
    public CreateOrderRequest(string product,int quantity){Product=product;Quantity=quantity;}
    public string Product { get; set; }=string.Empty;
    public int Quantity { get; set; }
    public string SchemaVersion { get; set; }="1.0";
}

public sealed class UpdateOrderRequest
{
    public UpdateOrderRequest() {}
    public UpdateOrderRequest(string product,int quantity){Product=product;Quantity=quantity;}
    public string Product { get; set; }=string.Empty;
    public int Quantity { get; set; }
    public string SchemaVersion { get; set; }="1.0";
}

public sealed class OrderResponse
{
    public OrderResponse() {}
    public OrderResponse(int id,string product,int quantity,DateTimeOffset createdAt,string schemaVersion="1.0")
    { Id=id; Product=product; Quantity=quantity; CreatedAt=createdAt; SchemaVersion=schemaVersion; }
    public int Id { get; set; }
    public string Product { get; set; }=string.Empty;
    public int Quantity { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string SchemaVersion { get; set; }="1.0";
}

public sealed class PublishOrderRequest
{
    public PublishOrderRequest() {}
    public PublishOrderRequest(int orderId,string product,int quantity,int sequenceNumber=1)
    {OrderId=orderId;Product=product;Quantity=quantity;SequenceNumber=sequenceNumber;}
    public int OrderId { get; set; }
    public string Product { get; set; }=string.Empty;
    public int Quantity { get; set; }
    public int SequenceNumber { get; set; }=1;
}

public sealed class RemoteOrderRequest
{
    public RemoteOrderRequest() {}
    public RemoteOrderRequest(string product,int quantity,bool simulateLostResponse=false)
    {Product=product;Quantity=quantity;SimulateLostResponse=simulateLostResponse;}
    public string Product { get; set; }=string.Empty;
    public int Quantity { get; set; }
    public bool SimulateLostResponse { get; set; }
}
