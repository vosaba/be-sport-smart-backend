using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Notifications.Abstractions;

/// <summary>
/// The parent's email settings, checked by the dispatcher at send time (an email turned off after it was queued is
/// Skipped with <c>PreferenceOff</c>). G5-C3 stores the settings and replaces the default, which allows every email.
/// Staff emails don't ask.
/// </summary>
public interface IEmailPreferences
{
    Task<bool> AllowsEmailAsync(Guid parentUserId, EmailCategory category, CancellationToken ct);
}
