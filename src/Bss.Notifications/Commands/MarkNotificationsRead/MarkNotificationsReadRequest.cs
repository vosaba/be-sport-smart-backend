namespace Bss.Notifications.Commands.MarkNotificationsRead;

/// <summary>Items by id or by key (both may be given). Both empty or missing: every item ("Mark all read").</summary>
public class MarkNotificationsReadRequest
{
    public Guid[]? Ids { get; set; }

    /// <summary>Item keys (GetNotifications' <c>key</c>, G1-C7's item ids, e.g. <c>measure-again:{athleteId}:{date}</c>).</summary>
    public string[]? Keys { get; set; }
}
