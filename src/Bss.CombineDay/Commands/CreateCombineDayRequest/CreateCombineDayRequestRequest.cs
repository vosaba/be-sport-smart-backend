namespace Bss.CombineDay.Commands.CreateCombineDayRequest;

public class CreateCombineDayRequestRequest
{
    /// <summary>1 to 10 of the parent's athletes.</summary>
    public Guid[]? AthleteIds { get; set; }

    /// <summary>3 to 10 letters, digits, spaces or hyphens.</summary>
    public string? Zip { get; set; }

    /// <summary>1 to 7 of Mon Tue Wed Thu Fri Sat Sun.</summary>
    public string[]? PreferredDays { get; set; }

    /// <summary>7 to 20 characters of digits, spaces, + - ( ), at least 7 digits.</summary>
    public string? Phone { get; set; }
}
