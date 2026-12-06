namespace Bss.Notifications.Commands.UpdateNotificationPreferences;

/// <summary>
/// The shape of GetNotificationPreferences. Every part is optional: a category or a switch that is left out keeps its
/// value (so a card can send the one switch that changed).
/// </summary>
public class UpdateNotificationPreferencesRequest
{
    public ChannelPreferencesUpdate? CombineDay { get; set; }

    public ChannelPreferencesUpdate? MeasureAgain { get; set; }
}

public class ChannelPreferencesUpdate
{
    public bool? InApp { get; set; }

    public bool? Email { get; set; }
}
