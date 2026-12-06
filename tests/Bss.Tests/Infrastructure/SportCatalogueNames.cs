namespace Bss.Tests.Infrastructure;

/// <summary>
/// The 48 Sport computation names production has (names only: they are public in the translations; the formulas stay
/// out of this repo). 30 standalone sports (Volleyball included) and 18 positions in 4 groups: 33 catalogue rows.
/// </summary>
public static class SportCatalogueNames
{
    public static readonly string[] Standalone =
    [
        "acrobatics_and_tumbling", "archery", "badminton", "baseball", "basketball", "bowling",
        "cross_country_track_field", "diving", "equestrian_horseback", "fencing", "field_hockey", "golf", "gymnastics",
        "ice_hockey", "lacrosse", "riflery", "rowing", "rugby", "sailing", "skiing_nordic", "soccer", "squash",
        "swimming", "synchronized_swimming", "team_handball", "tennis", "triathlon", "volleyball", "water_polo",
        "wrestling",
    ];

    public static readonly string[] VolleyballPositions =
    [
        "volleyball_outside_hitter", "volleyball_setter", "volleyball_rightside_hitter", "volleyball_middle_blocker",
        "libero", "defensive_specialist",
    ];

    public static readonly string[] FootballPositions =
    [
        "football_quarterback", "football_running_back", "football_wide_receiver", "football_tight_end",
        "football_offensive_lineman",
    ];

    public static readonly string[] SoftballPositions =
        ["softball_pitcher", "softball_catcher", "softball_infielder", "softball_outfielder"];

    public static readonly string[] StuntCheerPositions =
        ["stunt_cheer_flyer", "stunt_cheer_base", "stunt_cheer_back_spot"];

    public static readonly string[] Positions =
        [.. VolleyballPositions, .. FootballPositions, .. SoftballPositions, .. StuntCheerPositions];

    public static readonly string[] All = [.. Standalone, .. Positions];
}
