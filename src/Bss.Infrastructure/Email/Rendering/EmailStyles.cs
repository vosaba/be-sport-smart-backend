using System.Text.RegularExpressions;

namespace Bss.Infrastructure.Email.Rendering;

/// <summary>
/// The Varsity Heritage email look (redesign p09 "Emails", p10 "Staff emails", p13 reset email), as inline styles:
/// no stylesheet, no web fonts, no images, so every mail client shows the same thing. Colours are the brand tokens.
/// </summary>
internal static partial class EmailStyles
{
    public const string Navy950 = "#0C1528";
    public const string Navy900 = "#14213D";
    public const string Navy800 = "#1C2E57";
    public const string Blue600 = "#2F5CA8";
    public const string Red600 = "#B8322A";
    public const string Gold400 = "#F2B632";
    public const string Cream50 = "#FFFCF5";
    public const string Cream100 = "#FAF4E6";
    public const string Cream400 = "#CDBE9C";
    public const string Slate600 = "#4B5670";

    public const string Body = "Arial, Helvetica, sans-serif";
    public const string Display = "Georgia, 'Times New Roman', serif";

    /// <summary>The athlete colours (frontend tokens.ts), for the ticket's edge. Unknown → navy.</summary>
    public static string AthleteColour(string? token) => token switch
    {
        "blue" => "#2F5CA8",
        "red" => "#B8322A",
        "green" => "#2C6E49",
        "purple" => "#7A3E9D",
        "orange" => "#AD5F0A",
        "teal" => "#0E7C86",
        _ => Navy800,
    };

    public const string H1 = $"margin:0 0 12px;font-family:{Display};font-size:24px;line-height:1.2;font-weight:700;color:{Navy900};";
    public const string H2 = $"margin:0 0 10px;font-family:{Body};font-size:18px;line-height:1.25;font-weight:700;color:{Navy900};";
    public const string P = "margin:0 0 12px;";
    public const string Note = $"margin:0 0 12px;font-size:14px;color:{Slate600};";
    public const string Ul = "margin:0 0 12px;padding-left:20px;";
    public const string Li = "margin:0 0 3px;";
    public const string Link = $"color:{Blue600};font-weight:600;";
    public const string Button =
        $"display:inline-block;background:{Navy800};color:{Cream50};font-family:{Body};font-weight:700;letter-spacing:.08em;" +
        $"text-transform:uppercase;font-size:15px;line-height:1.2;padding:12px 20px;border-radius:8px;border:2px solid {Navy950};" +
        "text-decoration:none;";

    /// <summary>
    /// Gives the plain tags a template may use their inline style: <c>&lt;h1&gt;</c>, <c>&lt;h2&gt;</c>,
    /// <c>&lt;p&gt;</c>, <c>&lt;p class="note"&gt;</c>, <c>&lt;ul&gt;</c>, <c>&lt;li&gt;</c>,
    /// <c>&lt;a href=…&gt;</c> and <c>&lt;a class="button" href=…&gt;</c>. Runs on the template text when it is loaded,
    /// never on model values.
    /// </summary>
    public static string Inline(string html)
    {
        html = html.Replace("<h1>", $"<h1 style=\"{H1}\">")
            .Replace("<h2>", $"<h2 style=\"{H2}\">")
            .Replace("<p class=\"note\">", $"<p style=\"{Note}\">")
            .Replace("<p>", $"<p style=\"{P}\">")
            .Replace("<ul>", $"<ul style=\"{Ul}\">")
            .Replace("<li>", $"<li style=\"{Li}\">")
            .Replace("<a class=\"button\" href=", $"<a style=\"{Button}\" href=");
        return PlainLink().Replace(html, $"<a style=\"{Link}\" href=");
    }

    [GeneratedRegex("<a href=")]
    private static partial Regex PlainLink();
}
