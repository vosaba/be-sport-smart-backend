namespace Bss.Core.Engine.Services.SportCatalog;

/// <summary>A sport whose entries are positions: its key, and its positions' computation names in display order.</summary>
public sealed record SportGroup(string Key, IReadOnlyList<string> Positions);

/// <summary>
/// The sports that have positions (names only; the formulas stay in the database). Computation names can't be grouped
/// by prefix: two volleyball positions (<c>libero</c>, <c>defensive_specialist</c>) have none.
///
/// A group's own computation is the Sport computation named like the group key, when there is one (today only
/// <c>volleyball</c>; Football, Softball and Stunt Cheer have only positions). Every Sport computation that is
/// neither a group key nor a position here is a standalone sport, so sports an admin adds appear without a code change;
/// a new position, though, shows as a standalone sport until it is added here.
/// </summary>
public static class SportGroups
{
    public static readonly IReadOnlyList<SportGroup> All =
    [
        new("volleyball",
        [
            "volleyball_outside_hitter",
            "volleyball_setter",
            // Spelled so in the database; the translation file's key is volleyball_right_side_hitter.
            "volleyball_rightside_hitter",
            "volleyball_middle_blocker",
            "libero",
            "defensive_specialist",
        ]),
        new("football",
        [
            "football_quarterback",
            "football_running_back",
            "football_wide_receiver",
            "football_tight_end",
            "football_offensive_lineman",
        ]),
        new("softball",
        [
            "softball_pitcher",
            "softball_catcher",
            "softball_infielder",
            "softball_outfielder",
        ]),
        new("stunt_cheer",
        [
            "stunt_cheer_flyer",
            "stunt_cheer_base",
            "stunt_cheer_back_spot",
        ]),
    ];
}
