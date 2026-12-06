using System.Diagnostics;

namespace Mango.Infrastructure.Tests.Outbox;

/// <summary>
/// The trace context <see cref="OutboxMessage.Create"/> captures from <see cref="Activity.Current"/>
/// (BUG-TRACE-001). Each test starts and disposes its own activity, which restores the previous one.
/// </summary>
public class OutboxMessageTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Create_When_W3CActivityIsCurrent_Then_CapturesItsTraceparentAndTracestate()
    {
        // Arrange
        using var request = StartActivity(ActivityIdFormat.W3C, traceState: "mango=checkout,vendor=1");

        // Act
        var message = OutboxMessage.Create(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"), null, Now);

        // Assert
        message.TraceParent.ShouldBe(request.Id);
        message.TraceParent.ShouldStartWith($"00-{request.TraceId}-{request.SpanId}-");
        Flags(message.TraceParent).HasFlag(ActivityTraceFlags.Recorded).ShouldBeTrue();
        message.TraceState.ShouldBe("mango=checkout,vendor=1");
    }

    [Fact]
    public void Create_When_CurrentActivityIsNotSampled_Then_CapturesItsTraceparentWithTheFlagOff()
    {
        // Arrange - the hops after it keep the trace id and the sampling decision.
        using var request = StartActivity(ActivityIdFormat.W3C, recorded: false);

        // Act
        var message = OutboxMessage.Create(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"), null, Now);

        // Assert
        message.TraceParent.ShouldBe(request.Id);
        Flags(message.TraceParent).HasFlag(ActivityTraceFlags.Recorded).ShouldBeFalse();
        message.TraceState.ShouldBeNull();
    }

    [Fact]
    public void Create_When_NoActivityIsCurrent_Then_CapturesNoTraceContextAndBuildsTheRowAsBefore()
    {
        // Arrange - e.g. the saga timeout sweeper, a background service.
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        var transactionId = Guid.NewGuid();

        // Act
        var message = OutboxMessage.Create(@event, transactionId, Now);

        // Assert
        message.TraceParent.ShouldBeNull();
        message.TraceState.ShouldBeNull();
        message.Id.ShouldBe(@event.Id);
        message.TransactionId.ShouldBe(transactionId);
        message.State.ShouldBe(OutboxMessageState.Pending);
        message.CreatedAt.ShouldBe(Now);
        message.Deserialize().ShouldBe(@event);
    }

    [Fact]
    public void Create_When_CurrentActivityHasAHierarchicalId_Then_CapturesNoTraceContext()
    {
        // Arrange
        using var request = StartActivity(ActivityIdFormat.Hierarchical, traceState: "mango=checkout");

        // Act
        var message = OutboxMessage.Create(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"), null, Now);

        // Assert
        message.TraceParent.ShouldBeNull();
        message.TraceState.ShouldBeNull();
    }

    [Theory]
    [InlineData(512, true)]
    [InlineData(513, false)]
    public void Create_When_TracestateIsLong_Then_KeepsItOnlyUpTo512CharactersAndAlwaysKeepsTheTraceparent(int length, bool kept)
    {
        // Arrange - dropped, never truncated: a cut could split a list member.
        var traceState = "mango=" + new string('a', length - "mango=".Length);
        using var request = StartActivity(ActivityIdFormat.W3C, traceState);

        // Act
        var message = OutboxMessage.Create(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"), null, Now);

        // Assert
        message.TraceParent.ShouldBe(request.Id);
        message.TraceState.ShouldBe(kept ? traceState : null);
    }

    /// <summary>The flags byte; .NET 11 also sets W3C level 2's random-trace-id bit, so compare bits, not text.</summary>
    private static ActivityTraceFlags Flags(string? traceParent)
        => ActivityContext.Parse(traceParent!, null).TraceFlags;

    private static Activity StartActivity(ActivityIdFormat format, string? traceState = null, bool recorded = true)
    {
        var activity = new Activity("POST /api/carts/checkout").SetIdFormat(format);
        activity.ActivityTraceFlags = recorded ? ActivityTraceFlags.Recorded : ActivityTraceFlags.None;
        activity.TraceStateString = traceState;
        return activity.Start();
    }
}
