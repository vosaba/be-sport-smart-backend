using Bss.Notifications.Models;

namespace Bss.Notifications.Commands.GetNotificationPreferences;

/// <summary>The four settings, in the shape G4-C7's NotificationsCard takes.</summary>
public sealed record NotificationPreferencesDto
{
    public required ChannelPreferencesDto CombineDay { get; init; }

    public required ChannelPreferencesDto MeasureAgain { get; init; }

    public static NotificationPreferencesDto From(NotificationPreference preference) => new()
    {
        CombineDay = new ChannelPreferencesDto { InApp = preference.CombineDayInApp, Email = preference.CombineDayEmail },
        MeasureAgain = new ChannelPreferencesDto { InApp = preference.MeasureAgainInApp, Email = preference.MeasureAgainEmail },
    };
}

public sealed record ChannelPreferencesDto
{
    public required bool InApp { get; init; }

    public required bool Email { get; init; }
}
