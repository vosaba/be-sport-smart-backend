using System.Text.RegularExpressions;
using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Infrastructure.Email.Rendering;

/// <summary>Loads and checks every registered template once (when the renderer is first used, at startup).</summary>
internal sealed partial class EmailTemplateStore
{
    private static readonly string[] ForbiddenHtml = ["<style", "<link", "<script", "<img", "<iframe", "<object", "<form", "url(", "@import", "javascript:"];

    private readonly Dictionary<string, LoadedTemplate> _templates;

    public EmailTemplateStore(IEnumerable<EmailTemplateRegistration> registrations)
    {
        _templates = new Dictionary<string, LoadedTemplate>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            if (_templates.ContainsKey(registration.Name))
            {
                throw new EmailTemplateException($"Email template '{registration.Name}' is registered twice.");
            }

            _templates[registration.Name] = Load(registration);
        }
    }

    public IReadOnlyCollection<LoadedTemplate> All => _templates.Values;

    public LoadedTemplate Get(string name)
        => _templates.TryGetValue(name, out var template)
            ? template
            : throw new EmailTemplateException($"Email template '{name}' is not registered.");

    private static LoadedTemplate Load(EmailTemplateRegistration registration)
    {
        var name = registration.Name;
        if (!EmailTemplateNames.IsValid(name))
        {
            throw new EmailTemplateException($"'{name}' is not a valid email template name (lower-case words and hyphens).");
        }

        if (registration.Category == EmailCategory.Account && string.IsNullOrWhiteSpace(registration.FooterNote))
        {
            throw new EmailTemplateException($"Email template '{name}': an Account email needs a footer note (why it was sent).");
        }

        var subject = Read(registration, ".subject.txt").Trim();
        var html = Read(registration, ".html");
        var text = Read(registration, ".txt");

        if (subject.Length == 0 || subject.Contains('\n') || subject.Contains('\r'))
        {
            throw new EmailTemplateException($"Email template '{name}': the subject must be one non-empty line.");
        }

        var subjectKeys = KeysOf(name, subject);
        var forbidden = subjectKeys.Where(x => !EmailModel.SubjectKeys.Contains(x)).ToList();
        if (forbidden.Count > 0)
        {
            throw new EmailTemplateException(
                $"Email template '{name}': the subject may only use {{{{zip}}}}, {{{{count}}}} and {{{{date}}}}, " +
                $"not {string.Join(", ", forbidden.Select(x => "{{" + x + "}}"))}.");
        }

        foreach (var marker in ForbiddenHtml)
        {
            if (html.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                throw new EmailTemplateException($"Email template '{name}': the HTML may not use '{marker}' (inline styles only, no images or scripts).");
            }
        }

        var bodyKeys = new HashSet<string>(KeysOf(name, html).Concat(KeysOf(name, text)), StringComparer.Ordinal);
        return new LoadedTemplate(
            name,
            registration.Category,
            registration.FooterNote,
            subject,
            EmailStyles.Inline(html.Trim()),
            text.Trim(),
            new HashSet<string>(subjectKeys, StringComparer.Ordinal),
            bodyKeys);
    }

    private static string Read(EmailTemplateRegistration registration, string suffix)
    {
        var fileName = registration.Name + suffix;
        var matches = registration.Assembly.GetManifestResourceNames()
            .Where(x => x.Equals(fileName, StringComparison.Ordinal) || x.EndsWith("." + fileName, StringComparison.Ordinal))
            .ToList();

        if (matches.Count != 1)
        {
            throw new EmailTemplateException(
                $"Email template '{registration.Name}': expected one embedded resource '{fileName}' in " +
                $"{registration.Assembly.GetName().Name}, found {matches.Count}.");
        }

        using var stream = registration.Assembly.GetManifestResourceStream(matches[0])!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    /// <summary>The placeholder keys of a part; a stray <c>{{</c> or <c>}}</c> is an error.</summary>
    internal static IReadOnlyList<string> KeysOf(string template, string part)
    {
        var keys = Placeholder().Matches(part).Select(x => x.Groups[1].Value).ToList();
        var rest = Placeholder().Replace(part, string.Empty);
        if (rest.Contains("{{") || rest.Contains("}}"))
        {
            throw new EmailTemplateException($"Email template '{template}': a placeholder is malformed (use {{{{key}}}}).");
        }

        return keys;
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}")]
    internal static partial Regex Placeholder();
}

internal sealed record LoadedTemplate(
    string Name,
    EmailCategory Category,
    string? FooterNote,
    string Subject,
    string Html,
    string Text,
    IReadOnlySet<string> SubjectKeys,
    IReadOnlySet<string> BodyKeys);
