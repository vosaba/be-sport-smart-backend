using Microsoft.AspNetCore.Identity;

namespace Bss.Identity.Models;

public class ApplicationUser : IdentityUser<Guid>
{
    public const int DisplayNameMaxLength = 60;

    /// <summary>
    /// The parent's name as they want it shown (G4-C1), e.g. "Dana Parker"; null when not set (pages then show the
    /// email). Trimmed, at most <see cref="DisplayNameMaxLength"/> characters. Never logged.
    /// </summary>
    public string? DisplayName { get; set; }
}
