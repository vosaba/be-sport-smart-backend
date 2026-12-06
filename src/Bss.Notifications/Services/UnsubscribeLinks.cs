using System.Globalization;
using System.Security.Cryptography;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Bss.Notifications.Abstractions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Bss.Notifications.Services;

internal sealed class UnsubscribeLinks(IDataProtectionProvider dataProtection, IOptions<FrontendConfiguration> frontend) : IUnsubscribeLinks
{
    public const string Purpose = "Bss.Notifications.Unsubscribe.v1";
    public const string Path = "/unsubscribe#t=";

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);

    private readonly ITimeLimitedDataProtector _protector = dataProtection.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    public string CreateUrl(Guid parentUserId, EmailCategory category)
        => frontend.Value.BaseUrl.Trim().TrimEnd('/') + Path + CreateToken(parentUserId, category);

    public string CreateToken(Guid parentUserId, EmailCategory category, DateTimeOffset? expiresAt = null)
    {
        if (!category.IsParentNotification())
        {
            throw new ArgumentException("Only CombineDay and MeasureAgain emails have an unsubscribe link.", nameof(category));
        }

        var payload = string.Create(CultureInfo.InvariantCulture, $"{parentUserId:D}|{category}");
        return _protector.Protect(payload, expiresAt ?? DateTimeOffset.UtcNow.Add(Lifetime));
    }

    public bool TryReadToken(string? token, out Guid parentUserId, out EmailCategory category)
    {
        parentUserId = Guid.Empty;
        category = default;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048)
        {
            return false;
        }

        string payload;
        try
        {
            payload = _protector.Unprotect(token, out _);
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }

        var parts = payload.Split('|');
        return parts.Length == 2
            && Guid.TryParseExact(parts[0], "D", out parentUserId)
            && Enum.TryParse(parts[1], ignoreCase: false, out category)
            && category.IsParentNotification();
    }
}
