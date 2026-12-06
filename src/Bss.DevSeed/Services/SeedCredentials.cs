using System.Security.Cryptography;

namespace Bss.DevSeed.Services;

/// <summary>
/// The credentials file: KEY=VALUE lines, mode 0600. Written in place (the file may be a single-file bind mount,
/// which a rename would break). Values are never logged.
/// </summary>
internal sealed class SeedCredentials
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const string Header =
        "# Be Sport Smart dev seed accounts: made-up .test users on the local copy only.\n" +
        "# Written by Bss.DevSeed. Never commit, paste or print these values; helper scripts read them.\n";

    private readonly string _path;
    private readonly Dictionary<string, string> _values;

    private SeedCredentials(string path, Dictionary<string, string> values)
    {
        _path = path;
        _values = values;
    }

    public static SeedCredentials Load(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(path))
        {
            foreach (var line in File.ReadAllLines(path))
            {
                var separator = line.IndexOf('=');
                if (line.StartsWith('#') || separator <= 0)
                {
                    continue;
                }

                values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        return new SeedCredentials(path, values);
    }

    public string? Get(string key) => _values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

    public void Set(string key, string value) => _values[key] = value;

    public void Save()
    {
        var text = Header + string.Concat(_values.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}\n"));
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnly;
        }

        using (var stream = new FileStream(_path, options))
        {
            stream.SetLength(0);
            using var writer = new StreamWriter(stream);
            writer.Write(text);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_path, OwnerOnly);
        }
    }

    /// <summary>A random password that meets Identity's default rules (upper, lower, digit, symbol, length).</summary>
    public static string NewPassword()
    {
        var random = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', 'x').Replace('/', 'y');
        return $"Seed-{random}-a1A";
    }
}
