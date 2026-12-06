namespace Bss.Notifications.Commands.GetNotifications;

public class GetNotificationsRequest;

public sealed record GetNotificationsResponse
{
    /// <summary>Unread items among <see cref="Items"/> (the bell's badge).</summary>
    public required int UnreadCount { get; init; }

    /// <summary>Newest first: the last 90 days, at most 50, without the categories whose in-app setting is off.</summary>
    public required NotificationDto[] Items { get; init; }
}

/// <summary>One item. No names: the client has them in its athlete list.</summary>
public sealed record NotificationDto
{
    public required Guid Id { get; init; }

    /// <summary>
    /// Stable and unique, ids and dates only: G1-C7's item id. MeasureAgain: <c>measure-again:{athleteId}:{lastHeightOn}</c>.
    /// MarkNotificationsRead takes it.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>CombineDayRequested, CombineDayConfirmed, CombineDayMoved, CombineDayCancelled, CombineDayReminder, CombineDayResultsIn or MeasureAgain.</summary>
    public required string Type { get; init; }

    /// <summary>The same in G1-C7's <c>NotificationKind</c> spelling (<c>measureAgain</c>, <c>combineDayRequested</c>, …).</summary>
    public required string Kind { get; init; }

    /// <summary>CombineDay or MeasureAgain (the settings' categories).</summary>
    public required string Category { get; init; }

    public required Guid AthleteId { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required bool Read { get; init; }

    /// <summary>
    /// Strings only: requestId, ticketId, scheduledOn, startTime, timeZoneId, startsAtUtc, placeName, previousScheduledOn,
    /// previousStartTime, reason (Combine Day, G5-C5 to C7); lastMeasuredOn and dueOn (MeasureAgain; YYYY-MM-DD).
    /// </summary>
    public required IReadOnlyDictionary<string, string?> Data { get; init; }
}
