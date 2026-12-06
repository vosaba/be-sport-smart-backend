using System.Text;
using Bss.Infrastructure.Email.Abstractions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Identity.PasswordReset;

/// <summary>
/// The reset email (p13 "The reset email"): template <see cref="TemplateName"/> in <c>Emails/</c>, category Account,
/// so it carries the footer note below and no unsubscribe link (README decision 7 covers notification emails only).
/// </summary>
public static class PasswordResetEmail
{
    public const string TemplateName = "password-reset";

    /// <summary>The frontend page that reads the fragment (G6-C2).</summary>
    public const string Path = "/forgot-password";

    public const string FooterNote =
        "You get this email because someone asked to reset the password for this address. It has no unsubscribe link: it is not a notification.";

    public static IServiceCollection AddPasswordResetTemplate(this IServiceCollection services)
        => services.AddEmailTemplate(typeof(PasswordResetEmail).Assembly, TemplateName, EmailCategory.Account, FooterNote);

    /// <summary>
    /// <c>{baseUrl}/forgot-password#uid=&lt;userId&gt;&amp;token=&lt;base64url(token)&gt;</c>. Both values sit in the
    /// fragment, which browsers never send to a server or in a Referer; the frontend clears it from the address bar.
    /// </summary>
    public static string Link(string baseUrl, Guid userId, string token)
        => $"{baseUrl.Trim().TrimEnd('/')}{Path}#uid={userId:D}&token={EncodeToken(token)}";

    public static string EncodeToken(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    /// <summary>The token Identity issued, or null when the text isn't base64url of UTF-8.</summary>
    public static string? DecodeToken(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded) || encoded.Length > 4096)
        {
            return null;
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static EmailModel Model(string resetUrl) => new EmailModel().Set("resetUrl", resetUrl);
}
