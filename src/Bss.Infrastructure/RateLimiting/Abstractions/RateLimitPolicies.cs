namespace Bss.Infrastructure.RateLimiting.Abstractions;

/// <summary>
/// Named rate-limit policies (G5-C1). A handler opts in with <c>[EnableRateLimiting(RateLimitPolicies.SignIn)]</c> on
/// its class; the command endpoint copies class attributes into endpoint metadata. Each policy is a fixed window per
/// client address (IPv4 address, IPv6 /64 prefix); a rejected request gets 429 with <c>Retry-After</c> (seconds) and
/// the error code <see cref="RejectedErrorCode"/>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>5 per 15 minutes. G6-C1 <c>RequestPasswordReset</c>.</summary>
    public const string ResetRequest = "reset-request";

    /// <summary>10 per 15 minutes. G6-C1 <c>ResetPassword</c>.</summary>
    public const string ResetConfirm = "reset-confirm";

    /// <summary>10 per minute. G6-C1 <c>SignIn</c>, <c>SignUp</c>.</summary>
    public const string SignIn = "sign-in";

    /// <summary>30 per minute. G6-C5 <c>GetSharedAthlete</c>.</summary>
    public const string SharedLink = "shared-link";

    /// <summary>10 per minute. G5-C3 <c>UnsubscribeEmail</c>.</summary>
    public const string Unsubscribe = "unsubscribe";

    /// <summary>The <c>code</c> of a 429 answer's body.</summary>
    public const string RejectedErrorCode = "RateLimited";

    /// <summary>Default limits: policy → (permits, window).</summary>
    public static readonly IReadOnlyDictionary<string, (int PermitLimit, TimeSpan Window)> Defaults =
        new Dictionary<string, (int, TimeSpan)>
        {
            [ResetRequest] = (5, TimeSpan.FromMinutes(15)),
            [ResetConfirm] = (10, TimeSpan.FromMinutes(15)),
            [SignIn] = (10, TimeSpan.FromMinutes(1)),
            [SharedLink] = (30, TimeSpan.FromMinutes(1)),
            [Unsubscribe] = (10, TimeSpan.FromMinutes(1)),
        };
}
