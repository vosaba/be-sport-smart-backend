namespace Bss.DevSeed.Commands.Reseed;

public class ReseedRequest;

/// <summary>The seed after a reseed: the seed day and the new ids (the accounts and athletes are created again).</summary>
public class ReseedResponse
{
    public required DateOnly SeedDay { get; init; }

    public required Guid ParentUserId { get; init; }

    public required Guid SecondParentUserId { get; init; }

    public required Guid StaffUserId { get; init; }

    /// <summary>The seed family's athlete ids by first name (made-up names: Leo, Mia, Ava).</summary>
    public required IReadOnlyDictionary<string, Guid> Athletes { get; init; }
}
