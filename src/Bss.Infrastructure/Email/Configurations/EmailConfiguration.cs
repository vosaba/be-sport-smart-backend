using Bss.Infrastructure.Configuration.Abstractions;
using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Infrastructure.Email.Configurations;

/// <summary>Section <c>Email</c> (G5-C2). The defaults fail closed.</summary>
[Configuration]
public class EmailConfiguration
{
    /// <summary><c>SendGrid</c> (default, so production keeps working), <c>Pickup</c> or <c>Off</c>.</summary>
    public EmailMode Mode { get; set; } = EmailMode.SendGrid;

    /// <summary>
    /// True (the default, also when unset): only <see cref="RecipientAllowList"/> gets email. False lifts the
    /// restriction <b>only when the environment is Production</b> (the production App Service setting
    /// <c>Email__RestrictRecipients=false</c>, with Leonid's yes). Anywhere else false is ignored, the guard stays on
    /// and startup logs a warning.
    /// </summary>
    public bool RestrictRecipients { get; set; } = true;

    /// <summary>
    /// While restricted, the only recipients that get email: exact addresses (<c>leonid@example.com</c>) or domain
    /// patterns (<c>*.test</c>: the host is that domain or ends with it). Domain patterns are accepted only for reserved
    /// test domains (<c>.test</c>, <c>.example</c>, <c>.invalid</c>, <c>.localhost</c>, <c>example.com/net/org</c>),
    /// so a pattern can never open a real provider's domain; other entries are ignored with a startup warning.
    /// Empty (the default): nothing is sent.
    /// </summary>
    public string[] RecipientAllowList { get; set; } = [];

    /// <summary>Where <see cref="EmailMode.Pickup"/> writes .eml files (created with mode 0700, files 0600).</summary>
    public string? PickupDirectory { get; set; }
}

/// <summary>Section <c>Frontend</c>: where links in emails point (01-base conventions).</summary>
[Configuration]
public class FrontendConfiguration
{
    /// <summary>
    /// The app's address, without a trailing slash, e.g. <c>https://besportsmart.com</c>. The repo default is the local
    /// Vite address; production sets it (README open question 10).
    /// </summary>
    public string BaseUrl { get; set; } = "http://localhost:5174";
}
