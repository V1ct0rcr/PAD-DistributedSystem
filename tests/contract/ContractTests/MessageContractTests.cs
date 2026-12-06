using System.Text.Json;
using Contracts;
using Xunit;

namespace ContractTests;

public sealed class MessageContractTests
{
    [Fact]
    public void OrderCreatedContainsRequiredMetadata()
    {
        var message=new OrderCreatedMessage(
            "id",
            "corr",
            "OrderCreated",
            "1.0",
            DateTimeOffset.UtcNow,
            1,
            "product",
            2,
            1);

        var json=JsonSerializer.Serialize(message);

        Assert.Contains("\"messageId\"",json);
        Assert.Contains("\"correlationId\"",json);
        Assert.Contains("\"messageType\"",json);
        Assert.Contains("\"schemaVersion\"",json);
        Assert.Contains("\"occurredAt\"",json);
        Assert.Equal(TimeSpan.Zero,message.OccurredAt.Offset);
    }

    [Fact]
    public void HttpRequestContractsDefaultToSchemaVersionOne()
    {
        Assert.Equal("1.0",new CreateOrderRequest("p",1).SchemaVersion);
        Assert.Equal("1.0",new UpdateOrderRequest("p",1).SchemaVersion);
    }

    [Fact]
    public void NewOptionalJsonFieldsDoNotBreakDeserialization()
    {
        const string json="""
        {
          "messageId":"id",
          "correlationId":"corr",
          "messageType":"OrderCreated",
          "schemaVersion":"1.0",
          "occurredAt":"2026-11-30T18:00:00+00:00",
          "orderId":1,
          "product":"p",
          "quantity":2,
          "sequenceNumber":1,
          "futureOptionalField":"ignored"
        }
        """;

        var message=JsonSerializer.Deserialize<OrderCreatedMessage>(json);
        Assert.NotNull(message);
        Assert.Equal("id",message!.MessageId);
    }
}
