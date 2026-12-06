using Bss.Athletes.Dto;

namespace Bss.Athletes.Commands.CreateAthlete;

public class CreateAthleteRequest
{
    /// <summary>First name or nickname, 1 to 40 characters (trimmed).</summary>
    public string? Name { get; set; }

    public int BirthYear { get; set; }

    /// <summary>1 to 12; not in the future; the age today must be 5 to 18 (the age measure's range).</summary>
    public int BirthMonth { get; set; }

    /// <summary>"Male" or "Female".</summary>
    public string? Gender { get; set; }

    /// <summary>blue, red, green, purple, orange or teal.</summary>
    public string? Colour { get; set; }

    /// <summary>At most 5; keys only checked for shape here (B4 checks them against the catalogue).</summary>
    public AthletePlayDto[] Plays { get; set; } = [];

    /// <summary>The version of the consent text the parent accepted. Required.</summary>
    public string? ConsentVersion { get; set; }
}
