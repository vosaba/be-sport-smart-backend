using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;

namespace Bss.Notifications.Services;

/// <summary>The default until G5-C3 stores the parents' settings: every email is allowed.</summary>
internal sealed class AllowAllEmailPreferences : IEmailPreferences
{
    public Task<bool> AllowsEmailAsync(Guid parentUserId, EmailCategory category, CancellationToken ct) => Task.FromResult(true);
}
