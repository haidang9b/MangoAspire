using Mediator.Abstractions;
using System.Text.Json.Serialization;

namespace Mango.Core.Domain;

public interface ICommand<T> : IRequest<ResultModel<T>>, ITransactionRequest
    where T : notnull
{
}

public interface IQuery<T> : IRequest<ResultModel<T>>
    where T : notnull
{
}

/// <summary>
/// The outcome of a <see cref="ResultModel{T}"/> without its data, for pipeline behaviours whose
/// response type is an open generic.
/// </summary>
public interface IResultModel
{
    bool IsError { get; }
}

/// <summary>Lets a pipeline behaviour create a failed response without knowing its data type.</summary>
public interface IResultModel<TSelf> : IResultModel where TSelf : IResultModel<TSelf>
{
    /// <param name="errors">Every rule the request broke, at least one.</param>
    static abstract TSelf Invalid(IReadOnlyList<ValidationError> errors);
}

/// <summary>One rule that a request broke.</summary>
/// <param name="Property">Path of the property on the request, such as <c>Lines[1].Quantity</c>.</param>
/// <param name="Rule">The rule's code, such as <c>NotEmptyValidator</c>.</param>
/// <param name="Message">For the caller only: it can repeat the submitted value.</param>
public record ValidationError(string Property, string Rule, string Message)
{
    /// <summary>The property and the rule, without the message, so it is safe to log.</summary>
    public override string ToString() => $"{Property}: {Rule}";
}

public record ResultModel<T>(T? Data, bool IsError = false, string ErrorMessage = default!) : IResultModel<ResultModel<T>> where T : notnull
{
    /// <summary>
    /// The rules the request broke; empty unless its validator failed, and then its handler never ran.
    /// An integration handler must dead-letter such a command, but acknowledge a failure the handler
    /// itself returned. Not serialised: <c>ToHttpResult</c> writes the errors for clients.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<ValidationError> ValidationErrors { get; private init; } = [];

    public static ResultModel<T> Create(T? data, bool isError = false, string errorMessage = default!)
    {
        return new(data, isError, errorMessage);
    }

    public static ResultModel<T> Invalid(IReadOnlyList<ValidationError> errors)
    {
        return new(default, true, errors[0].Message) { ValidationErrors = errors };
    }
}
