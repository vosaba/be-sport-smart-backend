using Bss.Athletes.Dto;

namespace Bss.Athletes.Commands.UpdateAthlete;

public class UpdateAthleteRequest
{
    public Guid AthleteId { get; set; }

    public string? Name { get; set; }

    public int BirthYear { get; set; }

    /// <summary>A changed birth date must give an age of 5 to 18 today; an unchanged one is kept as it is.</summary>
    public int BirthMonth { get; set; }

    public string? Gender { get; set; }

    public string? Colour { get; set; }

    /// <summary>As in CreateAthlete: at most 5 sport catalogue entries, checked against the catalogue.</summary>
    public AthletePlayDto[] Plays { get; set; } = [];
}
