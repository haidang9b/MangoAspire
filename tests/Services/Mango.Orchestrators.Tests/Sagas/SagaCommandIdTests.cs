namespace Mango.Orchestrators.Tests.Sagas;

public class SagaCommandIdTests
{
    private static readonly string[] Steps =
    [
        SagaCommandId.CreateOrder, SagaCommandId.ReserveStock, SagaCommandId.CreatePayment,
        SagaCommandId.CompleteOrder, SagaCommandId.CancelOrder, SagaCommandId.ReleaseStock,
    ];

    [Fact]
    public void For_When_SameCorrelationAndStep_Then_ReturnsSameId()
    {
        // Arrange
        var correlationId = Guid.NewGuid();

        // Act
        var first = SagaCommandId.For(correlationId, SagaCommandId.CreatePayment);
        var second = SagaCommandId.For(correlationId, SagaCommandId.CreatePayment);

        // Assert
        second.ShouldBe(first);
    }

    [Fact]
    public void For_When_StepsDiffer_Then_ReturnsDifferentIds()
    {
        // Arrange
        var correlationId = Guid.NewGuid();

        // Act
        var ids = Steps.Select(step => SagaCommandId.For(correlationId, step)).ToList();

        // Assert
        ids.Distinct().Count().ShouldBe(Steps.Length);
    }

    [Fact]
    public void For_When_CorrelationsDiffer_Then_ReturnsDifferentIds()
    {
        // Act
        var first = SagaCommandId.For(Guid.NewGuid(), SagaCommandId.ReleaseStock);
        var second = SagaCommandId.For(Guid.NewGuid(), SagaCommandId.ReleaseStock);

        // Assert
        second.ShouldNotBe(first);
    }

    [Fact]
    public void For_When_GivenPublishedVersion5Example_Then_MatchesKnownId()
    {
        // Arrange: the DNS namespace from RFC 4122 and the example from Python's uuid documentation.
        var dnsNamespace = new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8");

        // Act
        var id = SagaCommandId.For(dnsNamespace, "python.org");

        // Assert
        id.ShouldBe(new Guid("886313e1-3b8a-5372-9b90-0c9aee199e5d"));
    }
}
