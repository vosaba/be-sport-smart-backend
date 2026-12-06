namespace Bss.Notifications.Services;

/// <summary>Error codes of the notification commands (<c>code</c> and <c>errorCode</c> in a 400 answer).</summary>
public static class NotificationErrorCodes
{
    /// <summary>UnsubscribeEmail: the link is tampered, expired (180 days), malformed, or its account is gone.</summary>
    public const string UnsubscribeLinkInvalid = "UnsubscribeLinkInvalid";

    /// <summary>MarkNotificationsRead: more ids and keys than <c>Notifications:MarkReadMax</c>. errorData: <c>max</c>.</summary>
    public const string TooManyNotificationIds = "TooManyNotificationIds";
}
