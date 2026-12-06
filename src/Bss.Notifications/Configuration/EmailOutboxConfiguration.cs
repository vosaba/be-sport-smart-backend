using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Notifications.Configuration;

/// <summary>Section <c>EmailOutbox</c> (G5-C2).</summary>
[Configuration]
public class EmailOutboxConfiguration
{
    public static readonly int[] DefaultRetryDelaysInMinutes = [1, 5, 30];

    /// <summary>The most emails one dispatcher run sends.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>Waits after a failed attempt; once all are used the email is Failed. Empty: 1, 5 and 30 minutes.</summary>
    public int[] RetryDelaysInMinutes { get; set; } = [];

    /// <summary>Finished emails (Sent, Skipped, Failed) are deleted after this many days.</summary>
    public int KeepFinishedDays { get; set; } = 30;

    public IReadOnlyList<TimeSpan> EffectiveRetryDelays
        => (RetryDelaysInMinutes.Length > 0 ? RetryDelaysInMinutes : DefaultRetryDelaysInMinutes)
            .Select(x => TimeSpan.FromMinutes(x)).ToList();
}

/// <summary>The staff address (<c>SendGrid:AdminEmail</c>), where staff emails go.</summary>
[Configuration("SendGrid")]
public class StaffEmailConfiguration
{
    public string AdminEmail { get; set; } = string.Empty;
}
