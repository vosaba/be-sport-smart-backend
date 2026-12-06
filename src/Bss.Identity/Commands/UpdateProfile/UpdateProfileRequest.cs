namespace Bss.Identity.Commands.UpdateProfile;

public class UpdateProfileRequest
{
    /// <summary>Trimmed; empty or only spaces clears it (null); at most 60 characters.</summary>
    public string? DisplayName { get; set; }
}
