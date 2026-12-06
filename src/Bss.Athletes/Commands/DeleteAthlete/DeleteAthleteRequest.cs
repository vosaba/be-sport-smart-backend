namespace Bss.Athletes.Commands.DeleteAthlete;

public class DeleteAthleteRequest
{
    public Guid AthleteId { get; set; }

    /// <summary>Also cancel the athlete's open Combine Day request (G5); without it such a delete answers CombineDayOpen.</summary>
    public bool CancelOpenCombineDay { get; set; }
}
