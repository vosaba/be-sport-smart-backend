namespace Bss.Athletes.Commands.GetAthleteValues;

public class GetAthleteValuesRequest
{
    public Guid AthleteId { get; set; }

    /// <summary>Also return every stored entry (Growth).</summary>
    public bool IncludeHistory { get; set; }
}
