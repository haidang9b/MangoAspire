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
    static abstract TSelf Invalid(string errorMessage);
}

public record ResultModel<T>(T? Data, bool IsError = false, string ErrorMessage = default!) : IResultModel<ResultModel<T>> where T : notnull
{
    /// <summary>
    /// The request failed its validator, so its handler never ran. An integration handler must
    /// dead-letter such a command, but acknowledge a failure the handler itself returned. Not part
    /// of the HTTP body.
    /// </summary>
    [JsonIgnore]
    public bool IsValidationError { get; private init; }

    public static ResultModel<T> Create(T? data, bool isError = false, string errorMessage = default!)
    {
        return new(data, isError, errorMessage);
    }

    public static ResultModel<T> Invalid(string errorMessage)
    {
        return new(default, true, errorMessage) { IsValidationError = true };
    }
}
