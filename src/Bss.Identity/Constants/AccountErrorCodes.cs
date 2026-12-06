namespace Bss.Identity.Constants;

/// <summary>
/// Error codes of the account commands (<c>code</c> in a 400 answer; G4-C1, and DeleteAccount in G4-C2). Messages are
/// fixed texts: they never repeat a name, an email address or a password (every error message reaches the logs).
/// </summary>
public static class AccountErrorCodes
{
    /// <summary>The display name is longer than 60 characters or holds control characters. errorData: maxLength.</summary>
    public const string DisplayNameInvalid = "DisplayNameInvalid";

    /// <summary>The current password isn't right. Counted toward the lockout.</summary>
    public const string PasswordIncorrect = "PasswordIncorrect";

    /// <summary>The account has no password (created by Google or GitHub sign-in), so there is none to change.</summary>
    public const string NoPassword = "NoPassword";

    /// <summary>
    /// Too many wrong passwords: the account is locked for a few minutes (Identity's lockout, 5 tries, 5 minutes; it
    /// also holds for sign-in). The password isn't checked while locked. errorData: retryAfterSeconds.
    /// </summary>
    public const string TooManyTries = "TooManyTries";

    /// <summary>DeleteAccount on an account without a password: the typed email isn't the account's email.</summary>
    public const string EmailMismatch = "EmailMismatch";

    /// <summary>DeleteAccount on an Admin account: admins are removed by another admin.</summary>
    public const string AdminAccount = "AdminAccount";

    /// <summary>
    /// 500 from DeleteAccount: a step failed after the deletion started. The security stamp may already have changed
    /// (this device is signed out); signing in again and deleting again finishes the job. errorData: step.
    /// </summary>
    public const string DeleteAccountIncomplete = "DeleteAccountIncomplete";
}
