namespace Bss.Identity.Commands.DeleteAccount;

public class DeleteAccountRequest
{
    /// <summary>Accounts with a password: the password (checked with the lockout).</summary>
    public string? Password { get; set; }

    /// <summary>Accounts without a password (Google or GitHub sign-in): the account's email (case ignored).</summary>
    public string? ConfirmEmail { get; set; }
}
