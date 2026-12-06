namespace Bss.Athletes.Commands.CreateAthleteShareLink;

public class CreateAthleteShareLinkRequest
{
    public Guid AthleteId { get; set; }

    /// <summary>
    /// When a link is already on: turn it off and make a new one ("Copy a new link"; the old address stops working at
    /// once). Without it, a link that is on answers <c>ShareLinkActive</c>.
    /// </summary>
    public bool Replace { get; set; }
}
