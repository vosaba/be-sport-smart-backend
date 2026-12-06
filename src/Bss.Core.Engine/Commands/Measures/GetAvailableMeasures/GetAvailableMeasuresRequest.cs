namespace Bss.Core.Engine.Commands.Measures.GetAvailableMeasures;

public class GetAvailableMeasuresRequest
{
    /// <summary>
    /// Also return the measures taken at a facility (shuttle run, throw, kick), flagged <c>atFacility</c>.
    /// False by default: today's production frontend shows every measure it receives.
    /// </summary>
    public bool IncludeFacility { get; set; }
}
