namespace Bss.Athletes.Commands.GetSharedAthlete;

public class GetSharedAthleteRequest
{
    /// <summary>The 22-character code from <c>/shared/{code}</c>. In the body, so it never appears in request logs.</summary>
    public string? Code { get; set; }
}
