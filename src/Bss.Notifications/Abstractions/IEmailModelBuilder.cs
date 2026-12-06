using System.Text.Json;
using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Notifications.Abstractions;

/// <summary>
/// Builds one template's model at send time from the outbox row's data (ids → today's names, so a renamed athlete
/// shows the new name). Registered per template with <c>AddOutboxEmail&lt;TBuilder&gt;</c>.
/// <para>
/// <b>Skip rules belong here</b> (validation G5-2): parent templates leave out athletes that no longer exist and
/// return <see cref="EmailBuildResult.Skip"/> with <c>AthleteDeleted</c> only when none is left; staff templates never
/// skip because an athlete or a request is gone, and keep in the row's data what they need after a deletion (ZIP,
/// dates, counts). Don't stage changes on the context here: the dispatcher saves the row's state only.
/// </para>
/// </summary>
public interface IEmailModelBuilder
{
    Task<EmailBuildResult> BuildAsync(EmailBuildContext context, CancellationToken ct);
}

/// <summary>What a model builder gets: the outbox row, without the address (the dispatcher adds it).</summary>
public sealed class EmailBuildContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public required Guid OutboxId { get; init; }

    public required string Template { get; init; }

    public required EmailCategory Category { get; init; }

    /// <summary>The parent the email goes to; null for staff emails.</summary>
    public required Guid? ParentUserId { get; init; }

    public required bool ToStaff { get; init; }

    public required DateTime CreatedAt { get; init; }

    /// <summary>The row's data as stored (JSON).</summary>
    public required string DataJson { get; init; }

    /// <summary>The row's data, read as <typeparamref name="T"/> (web JSON names: camelCase).</summary>
    public T Data<T>() => JsonSerializer.Deserialize<T>(DataJson, Json)
        ?? throw new InvalidOperationException($"Outbox email {OutboxId}: no data for {Template}.");
}

/// <summary>A model to send, or a reason to skip (<c>EmailSkipReasons</c>).</summary>
public sealed record EmailBuildResult(EmailModel? Model, string? SkipReason)
{
    public static EmailBuildResult Send(EmailModel model) => new(model ?? throw new ArgumentNullException(nameof(model)), null);

    public static EmailBuildResult Skip(string reason) => new(null, reason);
}
