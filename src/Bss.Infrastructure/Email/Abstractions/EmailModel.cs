using System.Text.RegularExpressions;

namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// The values for one email's <c>{{key}}</c> placeholders. A string is HTML-encoded in the HTML part and used as is in
/// the text part; an <see cref="EmailFragment"/> (built with <see cref="EmailBlocks"/>, which encodes its own input)
/// goes in as built. Subjects may only use the keys in <see cref="SubjectKeys"/>, and only with strings.
/// </summary>
public sealed partial class EmailModel
{
    /// <summary>The only keys a subject template may use: never a child's or a parent's name.</summary>
    public static readonly IReadOnlySet<string> SubjectKeys = new HashSet<string>(StringComparer.Ordinal) { "zip", "count", "date" };

    /// <summary>Keys the renderer fills itself: <c>baseUrl</c> (Frontend:BaseUrl), <c>settingsUrl</c>, <c>unsubscribeUrl</c>.</summary>
    public static readonly IReadOnlySet<string> ReservedKeys = new HashSet<string>(StringComparer.Ordinal) { "baseUrl", "settingsUrl", "unsubscribeUrl" };

    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

    /// <summary>
    /// The unsubscribe link for a parent notification email (category CombineDay or MeasureAgain). Required for those:
    /// rendering one without it throws (README decision 7). Ignored for staff and account emails.
    /// </summary>
    public string? UnsubscribeUrl { get; set; }

    public IReadOnlyCollection<string> Keys => _values.Keys;

    public EmailModel Set(string key, string value)
    {
        CheckKey(key);
        _values[key] = value ?? throw new ArgumentNullException(nameof(value), $"No value for '{key}'.");
        return this;
    }

    public EmailModel Set(string key, EmailFragment value)
    {
        CheckKey(key);
        _values[key] = value ?? throw new ArgumentNullException(nameof(value), $"No value for '{key}'.");
        return this;
    }

    internal bool TryGet(string key, out object value) => _values.TryGetValue(key, out value!);

    private static void CheckKey(string key)
    {
        if (string.IsNullOrEmpty(key) || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException($"'{key}' is not a valid placeholder key (letters, digits, underscore).", nameof(key));
        }

        if (ReservedKeys.Contains(key))
        {
            throw new ArgumentException($"'{key}' is filled by the renderer.", nameof(key));
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$")]
    internal static partial Regex KeyPattern();
}

/// <summary>
/// A piece of an email already made safe: HTML (encoded, inline-styled) and its plain-text twin. Only
/// <see cref="EmailBlocks"/> makes them, so model values can never carry raw HTML.
/// </summary>
public sealed class EmailFragment
{
    internal EmailFragment(string html, string text)
    {
        Html = html;
        Text = text;
    }

    public static EmailFragment Empty { get; } = new(string.Empty, string.Empty);

    public string Html { get; }

    public string Text { get; }
}

/// <summary>An email ready to send: subject, full HTML document (layout included) and the plain-text version.</summary>
public sealed record RenderedEmail(string Template, EmailCategory Category, string Subject, string Html, string Text);

/// <summary>A template's own problem (unknown template, a missing value, a subject key that isn't allowed).</summary>
public sealed class EmailTemplateException(string message) : Exception(message);

/// <summary>Renders a registered template with the shared layout (brand bar, body, footer).</summary>
public interface IEmailRenderer
{
    /// <summary>Throws <see cref="EmailTemplateException"/> for an unknown template or a missing value.</summary>
    RenderedEmail Render(string template, EmailModel model);

    /// <summary>The registered templates (tests render every one).</summary>
    IReadOnlyCollection<EmailTemplateInfo> Templates { get; }
}

/// <summary>A registered template: its name, category and the placeholder keys its parts use.</summary>
public sealed record EmailTemplateInfo(
    string Name,
    EmailCategory Category,
    IReadOnlySet<string> SubjectKeys,
    IReadOnlySet<string> BodyKeys);
