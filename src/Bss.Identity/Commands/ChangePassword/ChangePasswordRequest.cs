namespace Bss.Identity.Commands.ChangePassword;

public class ChangePasswordRequest
{
    public string? CurrentPassword { get; set; }

    /// <summary>Checked against Identity's password rules.</summary>
    public string? NewPassword { get; set; }
}
