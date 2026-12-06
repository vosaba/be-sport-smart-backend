using System.Net;
using System.Text;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Microsoft.Extensions.Options;

namespace Bss.Infrastructure.Email.Rendering;

/// <summary>
/// Fills a template's <c>{{key}}</c> placeholders (strings HTML-encoded in the HTML part; fragments as built) and
/// wraps the body in the shared layout (<see cref="EmailLayout"/>). A missing value throws. The subject takes only
/// <see cref="EmailModel.SubjectKeys"/>, as plain strings, so no name can reach it.
/// </summary>
internal sealed class EmailRenderer(EmailTemplateStore store, IOptions<FrontendConfiguration> frontend) : IEmailRenderer
{
    public IReadOnlyCollection<EmailTemplateInfo> Templates
        => store.All.Select(x => new EmailTemplateInfo(x.Name, x.Category, x.SubjectKeys, x.BodyKeys)).ToList();

    public RenderedEmail Render(string template, EmailModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var loaded = store.Get(template);
        var links = EmailLinks.Create(frontend.Value.BaseUrl, loaded, model);

        var subject = Fill(loaded, loaded.Subject, model, links, Part.Subject);
        var html = Fill(loaded, loaded.Html, model, links, Part.Html);
        var text = Fill(loaded, loaded.Text, model, links, Part.Text);

        return new RenderedEmail(
            loaded.Name,
            loaded.Category,
            subject,
            EmailLayout.Html(subject, html, loaded, links),
            EmailLayout.Text(text, loaded, links));
    }

    private enum Part
    {
        Subject,
        Html,
        Text,
    }

    private static string Fill(LoadedTemplate template, string part, EmailModel model, EmailLinks links, Part kind)
    {
        var result = EmailTemplateStore.Placeholder().Replace(part, match =>
        {
            var key = match.Groups[1].Value;
            var value = links.Get(key) is { } link ? link : Lookup(template, model, key, kind);

            return value switch
            {
                string s when kind == Part.Html => WebUtility.HtmlEncode(s),
                string s when kind == Part.Subject => OneLine(s),
                string s => s,
                EmailFragment f when kind == Part.Html => f.Html,
                EmailFragment f when kind == Part.Text => f.Text,
                _ => throw new EmailTemplateException(
                    $"Email template '{template.Name}': '{key}' in the subject must be plain text."),
            };
        });

        return kind == Part.Subject ? OneLine(result) : result;
    }

    private static object Lookup(LoadedTemplate template, EmailModel model, string key, Part kind)
    {
        if (kind == Part.Subject && !EmailModel.SubjectKeys.Contains(key))
        {
            throw new EmailTemplateException($"Email template '{template.Name}': the subject may not use '{key}'.");
        }

        return model.TryGet(key, out var value)
            ? value
            : throw new EmailTemplateException($"Email template '{template.Name}': the model has no value for '{key}'.");
    }

    /// <summary>Subjects are one line: control characters become spaces, runs of spaces one space.</summary>
    private static string OneLine(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            var next = char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c;
            if (next == ' ' && builder.Length > 0 && builder[^1] == ' ')
            {
                continue;
            }

            builder.Append(next);
        }

        return builder.ToString().Trim();
    }
}

/// <summary>The links the renderer fills itself: <c>baseUrl</c>, <c>settingsUrl</c>, <c>unsubscribeUrl</c>.</summary>
internal sealed record EmailLinks(string BaseUrl, string Host, string SettingsUrl, string? UnsubscribeUrl)
{
    /// <summary>G4-C7's anchor for the notifications card on the Family page.</summary>
    public const string SettingsPath = "/family#notifications";

    public static EmailLinks Create(string? baseUrl, LoadedTemplate template, EmailModel model)
    {
        var trimmed = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new EmailTemplateException("Frontend:BaseUrl must be an absolute http(s) address: links in emails use it.");
        }

        string? unsubscribe = null;
        if (template.Category.IsParentNotification())
        {
            if (string.IsNullOrWhiteSpace(model.UnsubscribeUrl)
                || !Uri.TryCreate(model.UnsubscribeUrl, UriKind.Absolute, out var unsubscribeUri)
                || (unsubscribeUri.Scheme != Uri.UriSchemeHttps && unsubscribeUri.Scheme != Uri.UriSchemeHttp))
            {
                throw new EmailTemplateException(
                    $"Email template '{template.Name}': a {template.Category} email needs an unsubscribe link (README decision 7).");
            }

            unsubscribe = model.UnsubscribeUrl;
        }

        return new EmailLinks(trimmed, uri.Authority, trimmed + SettingsPath, unsubscribe);
    }

    public string? Get(string key) => key switch
    {
        "baseUrl" => BaseUrl,
        "settingsUrl" => SettingsUrl,
        "unsubscribeUrl" => UnsubscribeUrl
            ?? throw new EmailTemplateException("Only parent notification emails have an unsubscribe link."),
        _ => null,
    };
}
