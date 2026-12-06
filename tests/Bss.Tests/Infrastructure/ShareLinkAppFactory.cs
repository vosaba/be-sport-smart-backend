namespace Bss.Tests.Infrastructure;

/// <summary>
/// The athletes app (<see cref="AthletesTestCatalogue"/>) on its own databases, logging at Debug for every category, so
/// the share-link tests see everything the app could write to its logs (EF Core's command log included: the tests also
/// use it to tell whether a request reached the database).
/// </summary>
public class ShareLinkAppFactory() : AthletesAppFactory("sharelinks")
{
    /// <summary>EF Core's log category for the SQL commands it runs.</summary>
    public const string DbCommandCategory = "Microsoft.EntityFrameworkCore.Database.Command";

    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["Logging:LogLevel:Default"] = "Debug",
        ["Logging:LogLevel:Bss"] = "Debug",
        ["Logging:LogLevel:Microsoft"] = "Debug",
    };

    /// <summary>How many SQL commands the app has logged so far.</summary>
    public int DbCommandsLogged => Logs.Lines.Count(x => x.Contains(" " + DbCommandCategory + ":", StringComparison.Ordinal));
}

[CollectionDefinition(Name)]
public sealed class ShareLinkCollection : ICollectionFixture<ShareLinkAppFactory>
{
    public const string Name = "ShareLinks";
}
