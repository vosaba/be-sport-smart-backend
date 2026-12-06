using System.Security.Cryptography;
using System.Text;
using Bss.Athletes.Services;

namespace Bss.Tests.Athletes;

/// <summary>G6-C5 share codes: 128 random bits as 22 base64url characters, a strict format check, SHA-256 for storage.</summary>
public class ShareCodeTests
{
    private const string Base64Url = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    [Fact]
    public void A_thousand_codes_are_22_base64url_characters_without_duplicates()
    {
        var codes = new ShareCodes(new CryptoShareCodeRandom());

        var made = Enumerable.Range(0, 1000).Select(_ => codes.NewCode()).ToList();

        made.ShouldAllBe(x => x.Length == 22 && x.All(c => Base64Url.Contains(c)));
        made.Distinct().Count().ShouldBe(1000);
        made.ShouldAllBe(x => ShareCodes.IsWellFormed(x));

        // Every alphabet character turns up somewhere (the first 21 characters carry 6 random bits each).
        string.Concat(made.Select(x => x[..21])).Distinct().Count().ShouldBe(64);
    }

    [Fact]
    public void A_code_is_the_16_bytes_of_the_injected_random_source()
    {
        var source = new RecordingRandom();
        var codes = new ShareCodes(source);

        var code = codes.NewCode();

        source.Requests.ShouldBe([16]);
        code.ShouldBe("AAECAwQFBgcICQoLDA0ODw");
        Convert.FromBase64String(code.Replace('-', '+').Replace('_', '/') + "==").ShouldBe(Enumerable.Range(0, 16).Select(x => (byte)x).ToArray());
    }

    [Fact]
    public void The_cryptographic_source_fills_the_bytes_with_random_numbers()
    {
        var first = new byte[16];
        var second = new byte[16];

        new CryptoShareCodeRandom().Fill(first);
        new CryptoShareCodeRandom().Fill(second);

        first.ShouldNotBe(second);
        first.ShouldNotBe(new byte[16]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AAECAwQFBgcICQoLDA0OD")]
    [InlineData("AAECAwQFBgcICQoLDA0ODwA")]
    [InlineData("AAECAwQFBgcICQoLDA0OD+")]
    [InlineData("AAECAwQFBgcICQoLDA0OD/")]
    [InlineData("AAECAwQFBgcICQoLDA0OD=")]
    [InlineData("AAECAwQFBgcICQoLDA0ODw\n")]
    [InlineData(" AAECAwQFBgcICQoLDA0OD")]
    [InlineData("AAECAwQFBgcICQoLDA0ODé")]
    [InlineData("AAECAwQFBgcICQoLDA0OD٣")]
    public void Malformed_codes_are_refused(string? code)
        => ShareCodes.IsWellFormed(code).ShouldBeFalse();

    [Theory]
    [InlineData("AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("k7Qm2x9dRt4LwZ8nBv3HpA")]
    [InlineData("____-----0000zzzzZZZZ9")]
    public void Well_formed_codes_pass(string code)
        => ShareCodes.IsWellFormed(code).ShouldBeTrue();

    [Fact]
    public void The_hash_is_the_SHA256_of_the_codes_characters()
        => ShareCodes.Hash("k7Qm2x9dRt4LwZ8nBv3HpA").ShouldBe(SHA256.HashData(Encoding.ASCII.GetBytes("k7Qm2x9dRt4LwZ8nBv3HpA")));

    private sealed class RecordingRandom : IShareCodeRandom
    {
        public List<int> Requests { get; } = [];

        public void Fill(Span<byte> bytes)
        {
            Requests.Add(bytes.Length);
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)i;
            }
        }
    }
}
