using System.Globalization;

namespace Bss.Infrastructure.Errors.Abstractions;

/// <summary>
/// A retryable "not yet": something the request needs is still warming up (e.g. a cache in the first seconds after
/// start). Answered as 503 with a <c>Retry-After</c> header and the usual error body; <c>errorData</c> carries
/// <c>retryAfterSeconds</c>. Clients retry; they never treat it as a final answer.
/// </summary>
public class NotReadyException(string message, string errorCode, int retryAfterSeconds = NotReadyException.DefaultRetryAfterSeconds)
    : OperationException(message, errorCode, new Dictionary<string, string>
    {
        ["retryAfterSeconds"] = retryAfterSeconds.ToString(CultureInfo.InvariantCulture),
    })
{
    public const int DefaultRetryAfterSeconds = 2;

    public int RetryAfterSeconds { get; } = retryAfterSeconds;

    public override int StatusCode => 503;
}
