using System.Globalization;
using System.Net.Mail;
using Bss.Infrastructure.Email.Configurations;

namespace Bss.Infrastructure.Email;

/// <summary>
/// The recipient guard's rules (G5-C2, 01-base B0.2), decided once at startup from the configuration and the
/// environment name. Fails closed:
/// - restricted unless <c>Email:RestrictRecipients</c> is false <b>and</b> the environment is Production;
/// - while restricted, only allow-list matches are sent; an empty list sends nothing;
/// - in every mode the recipient must be exactly one plain address (no display name, no list), parsed once.
/// </summary>
public sealed class EmailRecipientPolicy
{
    public const string ProductionEnvironment = "Production";

    /// <summary>Top-level domains reserved for tests and docs (RFC 2606, RFC 6761): never a real mailbox.</summary>
    private static readonly string[] ReservedTopLevelDomains = ["test", "example", "invalid", "localhost"];

    /// <summary>Second-level domains reserved for docs (RFC 2606).</summary>
    private static readonly string[] ReservedDomains = ["example.com", "example.net", "example.org"];

    private static readonly IdnMapping Idn = new();

    private readonly HashSet<string> _addresses;
    private readonly string[] _domains;

    private EmailRecipientPolicy(
        bool restricted,
        bool restrictionOffIgnored,
        HashSet<string> addresses,
        string[] domains,
        int ignoredEntries)
    {
        Restricted = restricted;
        RestrictionOffIgnored = restrictionOffIgnored;
        _addresses = addresses;
        _domains = domains;
        IgnoredEntries = ignoredEntries;
    }

    /// <summary>True: only the allow-list gets email.</summary>
    public bool Restricted { get; }

    /// <summary>True: <c>RestrictRecipients=false</c> was set outside Production and is ignored.</summary>
    public bool RestrictionOffIgnored { get; }

    /// <summary>Usable allow-list entries (exact addresses plus domain patterns).</summary>
    public int AllowListSize => _addresses.Count + _domains.Length;

    /// <summary>Allow-list entries that were ignored (malformed, or a pattern for a real domain).</summary>
    public int IgnoredEntries { get; }

    public static EmailRecipientPolicy Create(EmailConfiguration configuration, string? environmentName)
    {
        var isProduction = string.Equals(environmentName, ProductionEnvironment, StringComparison.OrdinalIgnoreCase);
        var wantsOff = !configuration.RestrictRecipients;

        var addresses = new HashSet<string>(StringComparer.Ordinal);
        var domains = new List<string>();
        var ignored = 0;

        foreach (var raw in configuration.RecipientAllowList ?? [])
        {
            var entry = (raw ?? string.Empty).Trim();
            if (entry.StartsWith("*.", StringComparison.Ordinal))
            {
                var domain = NormalizeHost(entry[2..]);
                if (domain != null && IsReservedDomain(domain))
                {
                    domains.Add(domain);
                }
                else
                {
                    ignored++;
                }
            }
            else if (TryParseSingle(entry, out var address))
            {
                addresses.Add(address.ToLowerInvariant());
            }
            else
            {
                ignored++;
            }
        }

        return new EmailRecipientPolicy(
            restricted: !(wantsOff && isProduction),
            restrictionOffIgnored: wantsOff && !isProduction,
            addresses,
            domains.Distinct().ToArray(),
            ignored);
    }

    /// <summary>
    /// Checks one recipient. <see cref="RecipientCheck.Address"/> is the parsed address the transport must use (never
    /// the raw value); <see cref="RecipientCheck.Domain"/> is the only part of it that may be logged.
    /// </summary>
    public RecipientCheck Check(string? to)
    {
        if (!TryParseSingle(to, out var address))
        {
            return new RecipientCheck(false, null, "(invalid)");
        }

        var host = address[(address.LastIndexOf('@') + 1)..];
        if (!Restricted)
        {
            return new RecipientCheck(true, address, host);
        }

        var allowed = _addresses.Contains(address.ToLowerInvariant())
            || _domains.Any(domain => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal));

        return new RecipientCheck(allowed, allowed ? address : null, host);
    }

    /// <summary>
    /// Exactly one plain address: <see cref="MailAddress"/> must parse it, with no display name, and give back the
    /// same text (so "a@x.test, b@gmail.com", "Name &lt;a@x.test&gt;" or anything with a line break is refused).
    /// Returns the address with the host lower-cased (IDN hosts in ASCII); matching lower-cases the whole address.
    /// </summary>
    private static bool TryParseSingle(string? value, out string address)
    {
        address = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 254)
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is ',' or ';' or '<' or '>'))
        {
            return false;
        }

        if (!MailAddress.TryCreate(trimmed, out var parsed)
            || !string.IsNullOrEmpty(parsed.DisplayName)
            || !string.Equals(parsed.Address, trimmed, StringComparison.Ordinal))
        {
            return false;
        }

        var host = NormalizeHost(parsed.Host);
        if (host == null || string.IsNullOrEmpty(parsed.User))
        {
            return false;
        }

        address = $"{parsed.User}@{host}";
        return true;
    }

    /// <summary>Lower-case ASCII host (IDN converted), or null when it isn't a plain dotted host name.</summary>
    private static string? NormalizeHost(string host)
    {
        try
        {
            var ascii = Idn.GetAscii(host.Trim()).ToLowerInvariant();
            if (ascii.Length == 0 || ascii.StartsWith('.') || ascii.EndsWith('.') || ascii.Contains(".."))
            {
                return null;
            }

            return ascii.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.') ? ascii : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsReservedDomain(string domain)
    {
        var topLevel = domain[(domain.LastIndexOf('.') + 1)..];
        return ReservedTopLevelDomains.Contains(topLevel)
            || ReservedDomains.Any(reserved => domain == reserved || domain.EndsWith("." + reserved, StringComparison.Ordinal));
    }
}

/// <summary>The guard's answer for one recipient.</summary>
public sealed record RecipientCheck(bool Allowed, string? Address, string Domain);
