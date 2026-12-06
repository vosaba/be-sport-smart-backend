using System.ComponentModel.DataAnnotations;

namespace Bss.Identity.Commands.ResetPassword;

/// <summary>
/// <see cref="UserId"/> and <see cref="Token"/> as the reset link's fragment gives them (<c>uid</c>, <c>token</c>).
/// Both are plain strings, so a malformed value answers <c>ResetLinkInvalid</c> like any other bad link.
/// </summary>
public class ResetPasswordRequest
{
    [Required]
    public string UserId { get; init; } = null!;

    [Required]
    public string Token { get; init; } = null!;

    [Required]
    public string NewPassword { get; init; } = null!;
}
