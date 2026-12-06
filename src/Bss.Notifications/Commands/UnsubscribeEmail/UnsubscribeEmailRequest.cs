namespace Bss.Notifications.Commands.UnsubscribeEmail;

public class UnsubscribeEmailRequest
{
    /// <summary>The token from the email's link (<c>/unsubscribe#t=&lt;token&gt;</c>). Never logged.</summary>
    public string? Token { get; set; }
}

public sealed record UnsubscribeEmailResponse
{
    /// <summary>The category whose email is now off: CombineDay or MeasureAgain.</summary>
    public required string Category { get; init; }
}
