namespace Bss.Identity.Dto;

/// <summary>The signed-in parent's account, as the Family page's account section shows it (G4-C1).</summary>
public class AccountDto
{
    public string? Email { get; init; }

    /// <summary>The name the parent set; null when none (pages show the email instead).</summary>
    public string? DisplayName { get; init; }

    /// <summary>False for accounts created by Google or GitHub sign-in: there is no password to change.</summary>
    public bool HasPassword { get; init; }

    public bool IsAdmin { get; init; }
}
