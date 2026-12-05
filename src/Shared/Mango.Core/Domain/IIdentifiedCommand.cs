namespace Mango.Core.Domain;

/// <summary>
/// Non-generic marker interface for idempotent commands.
/// Used for type checking without generic type parameter issues.
/// </summary>
public interface IIdentifiedCommand
{
    Guid Id { get; set; }

    /// <summary>
    /// The result for a duplicate that is skipped, typed as the command's own response
    /// (<c>ResultModel&lt;T&gt;</c>) so a pipeline behaviour can return it as-is.
    /// </summary>
    object CreateDefaultResult();
}

public interface IIdentifiedCommand<T> : ICommand<T>, IIdentifiedCommand where T : notnull
{
    T CreateDefaultResponse();

    // ResultModel<T>, not ResultModel<object>: the latter cannot be cast to the pipeline's
    // TResponse, so every duplicate used to throw InvalidCastException and be dead-lettered.
    object IIdentifiedCommand.CreateDefaultResult()
        => ResultModel<T>.Create(CreateDefaultResponse());
}
