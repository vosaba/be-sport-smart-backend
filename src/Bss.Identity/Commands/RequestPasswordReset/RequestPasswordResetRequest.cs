using System.ComponentModel.DataAnnotations;

namespace Bss.Identity.Commands.RequestPasswordReset;

public class RequestPasswordResetRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; init; } = null!;
}
