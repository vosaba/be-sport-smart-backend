using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Bss.Identity.PasswordReset;

/// <summary>
/// At most <see cref="PasswordResetConfiguration.MaxEmailsPerAddressPerHour"/> reset emails per address in any hour
/// (a sliding hour). Kept in memory, per app instance, keyed by a SHA-256 of the normalized address, so the address
/// itself is never held here. Extra requests are dropped silently by the job.
/// </summary>
public sealed class PasswordResetThrottle(TimeProvider timeProvider, IOptions<PasswordResetConfiguration> options)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly Dictionary<string, List<DateTimeOffset>> _sends = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    /// <summary>Takes one slot for this address; false when the hour's slots are used up.</summary>
    public bool TryAcquire(string normalizedEmail, out DateTimeOffset slot)
    {
        var key = Key(normalizedEmail);
        var now = timeProvider.GetUtcNow();
        slot = now;

        lock (_lock)
        {
            Prune(now);

            if (!_sends.TryGetValue(key, out var times))
            {
                times = [];
                _sends[key] = times;
            }

            if (times.Count >= Math.Max(0, options.Value.MaxEmailsPerAddressPerHour))
            {
                return false;
            }

            times.Add(now);
            return true;
        }
    }

    /// <summary>Gives a slot back (the email wasn't handed over, e.g. the transport failed and the job will retry).</summary>
    public void Release(string normalizedEmail, DateTimeOffset slot)
    {
        var key = Key(normalizedEmail);
        lock (_lock)
        {
            if (_sends.TryGetValue(key, out var times))
            {
                times.Remove(slot);
            }
        }
    }

    private void Prune(DateTimeOffset now)
    {
        List<string>? empty = null;
        foreach (var (key, times) in _sends)
        {
            times.RemoveAll(x => now - x >= Window);
            if (times.Count == 0)
            {
                (empty ??= []).Add(key);
            }
        }

        empty?.ForEach(x => _sends.Remove(x));
    }

    private static string Key(string normalizedEmail)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)));
}
