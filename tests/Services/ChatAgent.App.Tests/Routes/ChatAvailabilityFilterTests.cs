using ChatAgent.App.Routes;
using ChatAgent.App.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Shouldly;

namespace ChatAgent.App.Tests.Routes;

public class ChatAvailabilityFilterTests
{
    private static async Task<(object? Result, bool NextCalled)> InvokeAsync(bool enabled)
    {
        var availability = new Mock<IChatAvailability>();
        availability.Setup(x => x.IsEnabledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(enabled);
        var context = new DefaultEndpointFilterInvocationContext(new DefaultHttpContext());
        var nextCalled = false;

        var result = await new ChatAvailabilityFilter(availability.Object).InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return ValueTask.FromResult<object?>("next");
        });

        return (result, nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_When_ChatDisabled_Then_Returns503ProblemAndSkipsNext()
    {
        var (result, nextCalled) = await InvokeAsync(enabled: false);

        nextCalled.ShouldBeFalse();
        var problem = result.ShouldBeAssignableTo<IStatusCodeHttpResult>()!;
        problem.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        var details = result.ShouldBeAssignableTo<IValueHttpResult>()!.Value.ShouldBeOfType<ProblemDetails>();
        details.Title.ShouldBe("Chat is turned off");
        details.Detail.ShouldBe("An administrator has turned chat with the assistant off.");
        details.Extensions["code"].ShouldBe("chat_disabled");
    }

    [Fact]
    public async Task InvokeAsync_When_ChatEnabled_Then_CallsNext()
    {
        var (result, nextCalled) = await InvokeAsync(enabled: true);

        nextCalled.ShouldBeTrue();
        result.ShouldBe("next");
    }
}
