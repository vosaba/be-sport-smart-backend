using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Bss.Athletes.Services;

/// <summary>Where share codes get their randomness. Registered as <see cref="CryptoShareCodeRandom"/>; tests may inspect it.</summary>
public interface IShareCodeRandom
{
    void Fill(Span<byte> bytes);
}

/// <summary>The cryptographic random source: <see cref="RandomNumberGenerator"/>.</summary>
public sealed class CryptoShareCodeRandom : IShareCodeRandom
{
    public void Fill(Span<byte> bytes) => RandomNumberGenerator.Fill(bytes);
}

/// <summary>
/// Share codes (G6-C5): 16 random bytes (128 bits) written as 22 characters of base64url (A-Z, a-z, 0-9, '-', '_', no
/// padding). The database keeps only <see cref="Hash"/> of a code, and a code is looked up by its hash. A code is a
/// bearer secret like a session id: never log it, its hash or any part of either.
/// </summary>
public sealed partial class ShareCodes(IShareCodeRandom random)
{
    public const int Bytes = 16;

    public const int Length = 22;

    public string NewCode()
    {
        Span<byte> bytes = stackalloc byte[Bytes];
        random.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// The shape every code has: exactly 22 base64url characters (no trailing newline: \z, not $). Checked before any
    /// database query.
    /// </summary>
    public static bool IsWellFormed(string? code) => code is { Length: Length } && Format().IsMatch(code);

    /// <summary>SHA-256 of the code's ASCII bytes (32 bytes).</summary>
    public static byte[] Hash(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{22}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Format();
}
