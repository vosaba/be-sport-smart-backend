using System.Net;
using System.Text;
using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Infrastructure.Email.Rendering;

/// <summary>
/// The one email layout (p09 "Emails": "the brand bar, a short message, the ticket where there is one, one button"):
/// a navy brand bar with a gold rule, the body on cream, and a footer.
/// - Parent notifications: "Email settings" (→ /family#notifications) and "Unsubscribe from … emails".
/// - Staff: "Staff email. Sent to the admin address only." (no unsubscribe).
/// - Account (password reset): the template's footer note (no unsubscribe).
/// Table-based, inline styles only, no web fonts and no images; 560 px wide at most, one column on a phone.
/// </summary>
internal static partial class EmailLayout
{
    public const string BrandName = "Be Sport Smart";

    public static string Html(string subject, string body, LoadedTemplate template, EmailLinks links)
    {
        var s = EmailStyles.Body;
        var html = new StringBuilder()
            .Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
            .Append("<meta name=\"color-scheme\" content=\"light\">\n<meta name=\"supported-color-schemes\" content=\"light\">\n")
            .Append("<title>").Append(Encode(subject)).Append("</title>\n</head>\n")
            .Append($"<body style=\"margin:0;padding:0;background:{EmailStyles.Cream100};\">\n")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" ")
            .Append($"style=\"background:{EmailStyles.Cream100};\">\n<tr><td align=\"center\" style=\"padding:24px 12px;\">\n")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"max-width:560px;\">\n")
            // Brand bar
            .Append($"<tr><td style=\"background:{EmailStyles.Navy900};border-radius:10px 10px 0 0;border-bottom:4px solid {EmailStyles.Gold400};")
            .Append($"padding:14px 20px;font-family:{s};font-size:18px;line-height:1.2;font-weight:700;letter-spacing:.12em;")
            .Append($"text-transform:uppercase;color:{EmailStyles.Cream50};\">")
            .Append($"<span style=\"color:{EmailStyles.Gold400};\">&#9733;</span>&nbsp;").Append(BrandName).Append("</td></tr>\n")
            // Body
            .Append($"<tr><td style=\"background:{EmailStyles.Cream50};border:1px solid {EmailStyles.Cream400};border-top:0;")
            .Append($"border-radius:0 0 10px 10px;padding:20px 20px 8px;font-family:{s};font-size:16px;line-height:1.5;color:{EmailStyles.Navy900};\">\n")
            .Append(body).Append('\n')
            .Append("</td></tr>\n")
            // Footer
            .Append($"<tr><td style=\"padding:12px 6px 0;font-family:{s};font-size:13px;line-height:1.45;color:{EmailStyles.Slate600};\">\n")
            .Append(FooterHtml(template, links))
            .Append("</td></tr>\n</table>\n</td></tr>\n</table>\n</body>\n</html>\n");

        return html.ToString();
    }

    public static string Text(string body, LoadedTemplate template, EmailLinks links)
    {
        var text = new StringBuilder()
            .Append(BrandName.ToUpperInvariant()).Append("\n\n")
            .Append(ExtraBlankLines().Replace(body.Trim(), "\n\n")).Append("\n\n")
            .Append("--\n");

        if (template.Category.IsParentNotification())
        {
            text.Append("Email settings: ").Append(links.SettingsUrl).Append('\n')
                .Append(UnsubscribeLabel(template.Category)).Append(": ").Append(links.UnsubscribeUrl).Append('\n');
        }
        else if (template.Category == EmailCategory.Staff)
        {
            text.Append(StaffNote).Append('\n');
        }
        else
        {
            text.Append(template.FooterNote).Append('\n');
        }

        text.Append(BrandName).Append(" · ").Append(links.Host).Append('\n');
        return text.ToString();
    }

    public const string StaffNote = "Staff email. Sent to the admin address only.";

    /// <summary>"Unsubscribe from Combine Day emails", "Unsubscribe from “time to measure again” emails".</summary>
    public static string UnsubscribeLabel(EmailCategory category) => category switch
    {
        EmailCategory.CombineDay => "Unsubscribe from Combine Day emails",
        EmailCategory.MeasureAgain => "Unsubscribe from “time to measure again” emails",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Only parent notifications have an unsubscribe link."),
    };

    private static string FooterHtml(LoadedTemplate template, EmailLinks links)
    {
        var link = EmailStyles.Link;
        var footer = new StringBuilder();
        if (template.Category.IsParentNotification())
        {
            footer.Append("<p style=\"margin:0 0 4px;\">")
                .Append($"<a href=\"{Encode(links.SettingsUrl)}\" style=\"{link}\">Email settings</a> &middot; ")
                .Append($"<a href=\"{Encode(links.UnsubscribeUrl!)}\" style=\"{link}\">{Encode(UnsubscribeLabel(template.Category))}</a>")
                .Append("</p>\n");
        }
        else if (template.Category == EmailCategory.Staff)
        {
            footer.Append("<p style=\"margin:0 0 4px;\">").Append(StaffNote).Append("</p>\n");
        }
        else
        {
            footer.Append("<p style=\"margin:0 0 4px;\">").Append(Encode(template.FooterNote!)).Append("</p>\n");
        }

        footer.Append("<p style=\"margin:0;\">").Append(BrandName).Append(" &middot; ")
            .Append($"<a href=\"{Encode(links.BaseUrl)}\" style=\"color:{EmailStyles.Slate600};\">{Encode(links.Host)}</a></p>\n");
        return footer.ToString();
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    [System.Text.RegularExpressions.GeneratedRegex(@"\n[ \t]*\n(?:[ \t]*\n)+")]
    private static partial System.Text.RegularExpressions.Regex ExtraBlankLines();
}
