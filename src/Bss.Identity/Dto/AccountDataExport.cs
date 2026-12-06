namespace Bss.Identity.Dto;

/// <summary>
/// "Download my data" (G4-C2 ExportMyData): everything stored about the signed-in account and its athletes, as one
/// JSON file. Only this account's data: no password hash, security stamp, tokens, codes or other users' data.
/// </summary>
public class AccountDataExport
{
    /// <summary>When the file was made (UTC).</summary>
    public DateTime ExportedAt { get; init; }

    public required AccountDataExportAccount Account { get; init; }

    /// <summary>
    /// One entry per module that stores data (<c>IAccountDataContributor.Section</c>), in a fixed order: e.g.
    /// "legacyMeasureValues", "athletes"; later "notifications" (G5-C3), "combineDayRequests" (G5-C5),
    /// "shareLinks" (G6-C5). A section with no rows is an empty list.
    /// </summary>
    public required IReadOnlyDictionary<string, object?> Sections { get; init; }
}

/// <summary>The account part of the export.</summary>
public class AccountDataExportAccount
{
    public string? Email { get; init; }

    /// <summary>Null when the parent set no name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>False for accounts created by Google or GitHub sign-in.</summary>
    public bool HasPassword { get; init; }
}
