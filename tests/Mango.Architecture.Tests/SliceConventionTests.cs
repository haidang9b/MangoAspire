using EventBus.Abstractions;
using FluentValidation;
using Mango.Core.Domain;
using Mediator.Abstractions;

namespace Mango.Architecture.Tests;

public class SliceConventionTests
{
    private static readonly string[] AllowedRepositories =
    [
        "ChatAgent.App.Services.ChatHistoryRepository",
        "ChatAgent.App.Services.Interfaces.IChatHistoryRepository",
        "Mango.Infrastructure.ProcessedMessages.IProcessedMessageRepository",
        "Mango.Infrastructure.ProcessedMessages.ProcessedMessageRepository",
        "Mango.Orchestrators.Repositories.ISagaRepository",
        "Mango.Orchestrators.Repositories.SagaRepository",
    ];

    private static readonly Type[] DispatchTypes = [typeof(ISender), typeof(IPublisher), typeof(IMediator)];

    private static readonly Type[] RequestHandlers =
        [.. SourceTree.ConcreteTypes.Where(type => type.Implements(typeof(IRequestHandler<,>)))];

    [Fact]
    public void Commands_When_Declared_Then_HaveAValidatorInTheirSlice()
    {
        // Arrange
        var commands = SourceTree.ConcreteTypes
            .Where(type => type.Implements(typeof(IRequest<>)) && !type.Implements(typeof(IQuery<>)))
            .ToList();

        // Act
        var withoutValidator = commands
            .Where(command => !SourceTree.ConcreteTypes.Any(type =>
                type.Namespace == command.Namespace
                && typeof(IValidator<>).MakeGenericType(command).IsAssignableFrom(type)))
            .Select(command => command.FullName);

        // Assert
        commands.ShouldNotBeEmpty();
        withoutValidator.ShouldBeEmpty("Every command needs an AbstractValidator<T> in its slice.");
    }

    [Fact]
    public void Repositories_When_Declared_Then_AreOnlyTheDeliberateExceptions()
    {
        // Act
        var repositories = SourceTree.ServicesAndShared
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Name.Split('`')[0].EndsWith("Repository", StringComparison.Ordinal))
            .Select(type => type.FullName!.Split('`')[0]);

        // Assert
        repositories.ShouldBe(AllowedRepositories, ignoreOrder: true,
            "Handlers use the DbContext directly. The exceptions are listed in .agent/memory/architecture.md.");
    }

    [Fact]
    public void RequestHandlers_When_Declared_Then_AreInternal()
    {
        // Act
        var visible = RequestHandlers.Where(handler => handler.IsVisible).Select(handler => handler.FullName);

        // Assert
        RequestHandlers.ShouldNotBeEmpty();
        visible.ShouldBeEmpty("A public handler invites another slice to call it. Make it internal.");
    }

    [Fact]
    public void RequestHandlers_When_Constructed_Then_DoNotReachOtherSlices()
    {
        // Act
        var offenders = DependenciesOf(RequestHandlers)
            .Where(d => DispatchTypes.Contains(d.Dependency) || d.Dependency.Implements(typeof(IRequestHandler<,>))
                || (d.Dependency.IsGenericType && d.Dependency.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)))
            .Select(d => $"{d.Handler.FullName} -> {d.Dependency.Name}");

        // Assert
        offenders.ShouldBeEmpty("A slice never calls another slice. Share infrastructure only.");
    }

    [Fact]
    public void Handlers_When_Constructed_Then_DoNotTakeTheEventBus()
    {
        // Arrange
        var handlers = RequestHandlers
            .Concat(SourceTree.ConcreteTypes.Where(type => type.Implements(typeof(IIntegrationEventHandler<>))));

        // Act
        var offenders = DependenciesOf(handlers)
            .Where(d => d.Dependency == typeof(IEventBus))
            .Select(d => d.Handler.FullName);

        // Assert
        offenders.ShouldBeEmpty("Enqueue integration events through IOutbox, so they commit with the data.");
    }

    private static IEnumerable<(Type Handler, Type Dependency)> DependenciesOf(IEnumerable<Type> handlers)
        => from handler in handlers
           from constructor in handler.GetConstructors()
           from parameter in constructor.GetParameters()
           select (handler, parameter.ParameterType);
}
