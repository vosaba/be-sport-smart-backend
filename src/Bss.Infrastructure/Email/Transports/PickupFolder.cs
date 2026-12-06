using System.Text;
using Bss.Infrastructure.Email.Abstractions;

namespace Bss.Infrastructure.Email.Transports;

/// <summary>
/// The local mail drop. The folder is created with mode 0700 and every file with 0600 (owner only).
/// - <c>&lt;utc&gt;-&lt;template&gt;.eml</c>: an email the guard allowed (in Pickup mode only).
/// - <c>blocked-&lt;utc&gt;-&lt;template&gt;.eml</c>: a marker for an email the guard refused. It holds the template,
///   category and reason only: no address, no subject, no content (the local database is a copy of production with
///   real users, and a refused password reset would hold a working link).
/// </summary>
internal static class PickupFolder
{
    private const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static string Write(string directory, string template, DateTimeOffset now, string content, string prefix = "")
    {
        EnsureDirectory(directory);

        var stem = $"{prefix}{now.UtcDateTime:yyyyMMdd'T'HHmmss'.'fff'Z'}-{template}";
        for (var attempt = 1; ; attempt++)
        {
            var path = Path.Combine(directory, attempt == 1 ? $"{stem}.eml" : $"{stem}-{attempt}.eml");
            try
            {
                var fileOptions = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                };
                if (!OperatingSystem.IsWindows())
                {
                    fileOptions.UnixCreateMode = OwnerOnlyFile;
                }

                using var stream = new FileStream(path, fileOptions);
                var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);
                stream.Write(bytes);
                return path;
            }
            catch (IOException) when (File.Exists(path) && attempt < 100)
            {
                // Same millisecond and template: try the next suffix.
            }
        }
    }

    public static void WriteBlockedMarker(string directory, EmailMessage message, DateTimeOffset now)
    {
        var content = new StringBuilder()
            .Append("X-Bss-Template: ").Append(message.Template).Append("\r\n")
            .Append("X-Bss-Category: ").Append(message.Category).Append("\r\n")
            .Append("X-Bss-Skipped: ").Append(EmailSendResult.NotAllowedReason).Append("\r\n")
            .Append("Date: ").Append(now.ToString("r")).Append("\r\n")
            .Append("\r\n")
            .Append("Not sent: the recipient is not on Email:RecipientAllowList. ")
            .Append("The address and the content are not kept.\r\n")
            .ToString();

        Write(directory, message.Template, now, content, prefix: "blocked-");
    }

    private static void EnsureDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, DirectoryMode);
        }
    }
}
