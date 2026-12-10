using Mediator.Abstractions;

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

public record ResultModel<T>(T? Data, bool IsError = false, string ErrorMessage = default!) : IResultModel where T : notnull
{
    public static ResultModel<T> Create(T? data, bool isError = false, string errorMessage = default!)
    {
        return new(data, isError, errorMessage);
    }
}
