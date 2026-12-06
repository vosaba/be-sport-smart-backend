using System.Net;
using System.Text;
using Bss.Infrastructure.Email.Rendering;

namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// Building blocks for email models: each encodes its input and returns an <see cref="EmailFragment"/> with an HTML
/// and a plain-text version. The designs' pieces: the ticket ("Admit one athlete", the brand-book pass), the rows
/// table (results, the staff email's fields), lists and bold names.
/// </summary>
public static class EmailBlocks
{
    /// <summary>Plain text.</summary>
    public static EmailFragment Text(string text) => new(Encode(text), text);

    /// <summary>Bold text (e.g. an athlete's name in the body; never in a subject).</summary>
    public static EmailFragment Bold(string text) => new($"<b>{Encode(text)}</b>", text);

    /// <summary>Fragments one after the other.</summary>
    public static EmailFragment Join(params EmailFragment[] parts) => Join((IEnumerable<EmailFragment>)parts);

    public static EmailFragment Join(IEnumerable<EmailFragment> parts)
    {
        var list = parts.ToList();
        return new EmailFragment(string.Concat(list.Select(x => x.Html)), string.Concat(list.Select(x => x.Text)));
    }

    /// <summary>"Leo", "Leo and Mia", "Leo, Mia and Ava" (bold names by default).</summary>
    public static EmailFragment AndList(IEnumerable<string> names, bool bold = true)
    {
        var items = names.Select(x => bold ? Bold(x) : Text(x)).ToList();
        var parts = new List<EmailFragment>();
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                parts.Add(Text(i == items.Count - 1 ? " and " : ", "));
            }

            parts.Add(items[i]);
        }

        return Join(parts);
    }

    /// <summary>A paragraph (e.g. one line per athlete).</summary>
    public static EmailFragment Paragraph(EmailFragment content)
        => new($"<p style=\"{EmailStyles.P}\">{content.Html}</p>", content.Text + "\n\n");

    public static EmailFragment Paragraph(string text) => Paragraph(Text(text));

    /// <summary>
    /// The call-to-action button (navy, uppercase), as its own paragraph. <paramref name="url"/> must be an
    /// absolute http(s) address (build it from <c>Frontend:BaseUrl</c>); the text version shows "label: url".
    /// </summary>
    public static EmailFragment Button(string label, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("A button needs an absolute http(s) address.", nameof(url));
        }

        return new EmailFragment(
            $"<p style=\"{EmailStyles.P}\"><a href=\"{Encode(url)}\" style=\"{EmailStyles.Button}\">{Encode(label)}</a></p>",
            $"{label}: {url}\n\n");
    }

    /// <summary>A bulleted list.</summary>
    public static EmailFragment List(IEnumerable<string> items)
    {
        var list = items.ToList();
        var html = new StringBuilder($"<ul style=\"{EmailStyles.Ul}\">");
        foreach (var item in list)
        {
            html.Append($"<li style=\"{EmailStyles.Li}\">").Append(Encode(item)).Append("</li>");
        }

        html.Append("</ul>");
        return new EmailFragment(html.ToString(), string.Concat(list.Select(x => $"- {x}\n")));
    }

    /// <summary>Label and value rows with dashed rules (the results table; the staff email's fields).</summary>
    public static EmailFragment Rows(IEnumerable<KeyValuePair<string, string>> rows)
    {
        var list = rows.ToList();
        const string cell = $"padding:7px 0;border-bottom:1px dashed {EmailStyles.Cream400};vertical-align:top;";
        var html = new StringBuilder(
            "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" " +
            $"style=\"border-collapse:collapse;margin:0 0 14px;font-size:15px;\">");
        foreach (var (label, value) in list)
        {
            html.Append("<tr>")
                .Append($"<td style=\"{cell}color:{EmailStyles.Slate600};padding-right:12px;\">").Append(Encode(label)).Append("</td>")
                .Append($"<td style=\"{cell}text-align:right;font-weight:700;\">").Append(Encode(value)).Append("</td>")
                .Append("</tr>");
        }

        html.Append("</table>");
        return new EmailFragment(html.ToString(), string.Concat(list.Select(x => $"{x.Key}: {x.Value}\n")));
    }

    /// <summary>One ticket per athlete: the pass from the brand book (gold stub with the date).</summary>
    public static EmailFragment Ticket(EmailTicket ticket)
    {
        var colour = EmailStyles.AthleteColour(ticket.AthleteColour);
        const string line = "display:block;font-size:14.5px;line-height:1.35;";
        const string stubLabel = "display:block;font-size:13px;font-weight:700;letter-spacing:.1em;text-transform:uppercase;";

        var html = new StringBuilder()
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" ")
            .Append($"style=\"border-collapse:separate;border:2px solid {EmailStyles.Navy900};border-radius:10px;background:{EmailStyles.Cream50};margin:0 0 12px;\">")
            .Append("<tr>")
            .Append($"<td style=\"padding:10px 12px;border-left:7px solid {colour};vertical-align:middle;font-family:{EmailStyles.Body};color:{EmailStyles.Navy900};\">")
            .Append($"<span style=\"display:block;font-size:12px;font-weight:700;letter-spacing:.1em;text-transform:uppercase;color:{EmailStyles.Red600};\">")
            .Append(Encode(ticket.Overline)).Append("</span>")
            .Append("<span style=\"display:block;font-size:17px;font-weight:700;line-height:1.35;\">").Append(Encode(ticket.Athlete)).Append("</span>");

        if (!string.IsNullOrEmpty(ticket.PreviousWhen))
        {
            html.Append($"<span style=\"{line}color:{EmailStyles.Slate600};text-decoration:line-through;\">").Append(Encode(ticket.PreviousWhen)).Append("</span>");
        }

        html.Append($"<span style=\"{line}\">").Append(Encode(ticket.When)).Append("</span>")
            .Append($"<span style=\"{line}\">").Append(Encode(ticket.PlaceName)).Append("<br>").Append(Encode(ticket.PlaceAddress)).Append("</span>")
            .Append($"<span style=\"{line}color:{EmailStyles.Slate600};\">").Append(Encode(ticket.Events)).Append("</span>")
            .Append("</td>")
            .Append($"<td width=\"78\" style=\"width:78px;text-align:center;vertical-align:middle;padding:10px 6px;background:{EmailStyles.Gold400};")
            .Append($"border-left:2px dashed {EmailStyles.Navy900};border-radius:0 8px 8px 0;font-family:{EmailStyles.Body};color:{EmailStyles.Navy900};\">")
            .Append($"<span style=\"{stubLabel}\">").Append(Encode(ticket.StubDay)).Append("</span>")
            .Append($"<span style=\"display:block;font-family:{EmailStyles.Display};font-size:32px;line-height:1.05;font-weight:700;\">").Append(Encode(ticket.StubDate)).Append("</span>")
            .Append($"<span style=\"{stubLabel}\">").Append(Encode(ticket.StubMonth)).Append("</span>")
            .Append("<span style=\"display:block;font-size:15px;font-weight:700;margin-top:2px;\">").Append(Encode(ticket.StubTime)).Append("</span>")
            .Append("</td></tr></table>");

        var text = new StringBuilder()
            .Append(ticket.Overline.ToUpperInvariant()).Append('\n')
            .Append(ticket.Athlete).Append('\n');
        if (!string.IsNullOrEmpty(ticket.PreviousWhen))
        {
            text.Append("Was: ").Append(ticket.PreviousWhen).Append('\n');
        }

        text.Append(ticket.When).Append('\n')
            .Append(ticket.PlaceName).Append(", ").Append(ticket.PlaceAddress).Append('\n')
            .Append(ticket.Events).Append("\n\n");

        return new EmailFragment(html.ToString(), text.ToString());
    }

    internal static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
}

/// <summary>
/// One ticket. <see cref="When"/> is local to the place ("Sat 13 Mar, 10:30"); the stub repeats it in parts.
/// <see cref="PreviousWhen"/> (struck through) is for "moved". <see cref="AthleteColour"/> is the athlete's colour
/// token (blue, red, green, purple, orange, teal).
/// </summary>
public sealed record EmailTicket(
    string Athlete,
    string When,
    string PlaceName,
    string PlaceAddress,
    string Events,
    string StubDay,
    string StubDate,
    string StubMonth,
    string StubTime,
    string? AthleteColour = null,
    string Overline = "Admit one athlete",
    string? PreviousWhen = null);
