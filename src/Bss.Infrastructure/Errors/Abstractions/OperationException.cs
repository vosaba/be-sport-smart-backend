namespace Bss.Infrastructure.Errors.Abstractions;
public class OperationException : Exception
{
    public string ErrorCode { get; protected set; }
    public IEnumerable<string> ErrorDetails { get; protected set; } = [];

    /// <summary>
    /// Machine-readable details for the client (answered as <c>errorData</c>), e.g. <c>{ "requestedOn": "2026-12-05" }</c>.
    /// Dates are written as <c>YYYY-MM-DD</c>. Never put a child's name, an email address or a code here.
    /// </summary>
    public IReadOnlyDictionary<string, string> ErrorData { get; protected set; } = new Dictionary<string, string>();

    /// <summary>The HTTP status of the answer: 400 unless a derived exception says otherwise (e.g. 503 in <see cref="NotReadyException"/>).</summary>
    public virtual int StatusCode => 400;

    // Constructor accepting message and optional error code
    public OperationException(string message, string? errorCode = null)
        : base(message)
    {
        ErrorCode = errorCode ?? OperationErrorCodes.InternalError;
    }

    // Constructor accepting message, error code and machine-readable data
    public OperationException(string message, string errorCode, IReadOnlyDictionary<string, string> errorData)
        : base(message)
    {
        ErrorCode = errorCode;
        ErrorData = errorData;
    }

    // Constructor accepting message, details, and optional error code
    public OperationException(string message, IEnumerable<string> details, string? errorCode = null)
        : base(message)
    {
        ErrorCode = errorCode ?? OperationErrorCodes.InternalError;
        ErrorDetails = details ?? [];
    }

    // Constructor accepting message, details, error code, and inner exception
    public OperationException(string message, Exception innerException, IEnumerable<string> details, string? errorCode = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode ?? OperationErrorCodes.InternalError;
        ErrorDetails = details ?? [];
    }

    // Constructor accepting details and optional error code
    public OperationException(IEnumerable<string> details, string? errorCode = null)
        : this("Several problems occurred.", details, errorCode)
    {
    }

    // Constructor accepting message, error code, and inner exception
    public OperationException(string message, Exception innerException, string? errorCode = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode ?? OperationErrorCodes.InternalError;
    }
}
