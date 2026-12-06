namespace Bss.Athletes.Models;

/// <summary>
/// A young athlete on a parent's account. The parent (<see cref="ParentUserId"/>, an Identity user id) owns it;
/// every command loads it with the parent's id, so other parents' athletes read as not found.
/// The profile is checked by <c>AthleteProfileRules</c> before it gets here.
/// </summary>
public class Athlete
{
    // For EF Core.
    private Athlete()
    {
    }

    public Athlete(Guid parentUserId, AthleteProfile profile, string consentVersion, DateTime now)
    {
        now = StoredTime.Of(now);
        Id = Guid.NewGuid();
        ParentUserId = parentUserId;
        ConsentGivenAt = now;
        ConsentVersion = consentVersion;
        CreatedAt = now;
        Apply(profile, now);
    }

    public Guid Id { get; private set; }

    public Guid ParentUserId { get; private set; }

    /// <summary>First name or nickname, 1 to 40 characters, trimmed. Never logged.</summary>
    public string Name { get; private set; } = string.Empty;

    public int BirthYear { get; private set; }

    public int BirthMonth { get; private set; }

    /// <summary>One of the gender measure's options (<c>Male</c>, <c>Female</c>).</summary>
    public string Gender { get; private set; } = string.Empty;

    /// <summary>One of <see cref="AthleteColours.All"/>.</summary>
    public string Colour { get; private set; } = string.Empty;

    public List<AthletePlay> Plays { get; private set; } = [];

    public DateTime ConsentGivenAt { get; private set; }

    public string ConsentVersion { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void Update(AthleteProfile profile, DateTime now) => Apply(profile, now);

    private void Apply(AthleteProfile profile, DateTime now)
    {
        now = StoredTime.Of(now);
        Name = profile.Name;
        BirthYear = profile.BirthYear;
        BirthMonth = profile.BirthMonth;
        Gender = profile.Gender;
        Colour = profile.Colour;
        Plays = profile.Plays.ToList();
        UpdatedAt = now;
    }
}

/// <summary>The editable part of an athlete, already checked.</summary>
public sealed record AthleteProfile(
    string Name,
    int BirthYear,
    int BirthMonth,
    string Gender,
    string Colour,
    IReadOnlyList<AthletePlay> Plays);

/// <summary>
/// A sport the athlete plays: catalogue keys (B4), e.g. <c>volleyball</c> and the position entry's computation name
/// <c>volleyball_setter</c>. CreateAthlete and UpdateAthlete check the shape and the catalogue.
/// </summary>
public sealed record AthletePlay(string Sport, string? Position);

public static class AthleteColours
{
    /// <summary>The athlete colour tokens (B3a). Gold and navy are brand colours, not athlete colours.</summary>
    public static readonly IReadOnlyList<string> All = ["blue", "red", "green", "purple", "orange", "teal"];
}
