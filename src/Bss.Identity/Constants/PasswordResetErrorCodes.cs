namespace Bss.Identity.Constants;

/// <summary>Error codes of the password reset commands (G6-C1; <c>code</c> in a 400 answer).</summary>
public static class PasswordResetErrorCodes
{
    /// <summary>
    /// The reset link can't be used: unknown user, malformed, used, outdated (a newer reset or a password change) or
    /// expired. One code for all, so the answer says nothing more. No errorData.
    /// </summary>
    public const string ResetLinkInvalid = "ResetLinkInvalid";
}
