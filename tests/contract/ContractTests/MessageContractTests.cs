using Xunit;
using System.Text.Json;
using Contracts;
namespace ContractTests;
public sealed class MessageContractTests
{
 [Fact] public void OrderCreatedContainsRequiredMetadata(){var m=new OrderCreatedMessage("id",DateTimeOffset.UtcNow,"corr","1.0",1,"p",2,1);var j=JsonSerializer.Serialize(m);Assert.Contains("MessageId",j);Assert.Contains("Timestamp",j);Assert.Contains("CorrelationId",j);Assert.Contains("SchemaVersion",j);Assert.Contains("SequenceNumber",j);}
}
