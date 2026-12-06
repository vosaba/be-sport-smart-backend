namespace Bss.Infrastructure.Errors.Abstractions;

/// <summary>
/// The 400 answer for an <see cref="OperationException"/>. The first four fields are the ones today's production
/// frontend reads; <see cref="Code"/> (the same value as <see cref="ErrorCode"/>) and <see cref="ErrorData"/> were added
/// for the redesign, which reads only those two.
/// </summary>
public class OperationErrorResult
{
    public required string ErrorCode { get; init; } = string.Empty;
    public required string ErrorMessage { get; init; } = string.Empty;
    public required string[] ErrorDetails { get; init; } = [];
    public required string Detail { get; init; } = string.Empty;

    /// <summary>The error code again, under the name the redesign's frontend reads.</summary>
    public string Code => ErrorCode;

    /// <summary>Machine-readable details (string values; dates as <c>YYYY-MM-DD</c>); empty when there are none.</summary>
    public IReadOnlyDictionary<string, string> ErrorData { get; init; } = new Dictionary<string, string>();

    public static OperationErrorResult FromException(Exception exception)
    {
        if (exception is OperationException operationException)
        {
            return new OperationErrorResult
            {
                ErrorCode = operationException.ErrorCode,
                ErrorMessage = operationException.Message,
                ErrorDetails = operationException.ErrorDetails.ToArray(),
                Detail = operationException.ErrorDetails.Any() ? operationException.ErrorDetails.First() : operationException.Message,
                ErrorData = operationException.ErrorData,
            };
        }

        return new OperationErrorResult
        {
            ErrorCode = OperationErrorCodes.InternalError,
            ErrorMessage = exception.Message,
            ErrorDetails = [],
            Detail = exception.Message
        };
    }
}
