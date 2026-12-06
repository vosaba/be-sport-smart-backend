namespace Bss.Tests.Infrastructure;

/// <summary>The app with <see cref="AthletesTestCatalogue"/> (production measure names, made-up formulas), own databases.</summary>
public class AthletesAppFactory() : BssAppFactory("athletes")
{
    protected override Task SeedCoreAsync() => AthletesTestCatalogue.SeedAsync(Services);
}

[CollectionDefinition(Name)]
public sealed class AthletesCollection : ICollectionFixture<AthletesAppFactory>
{
    public const string Name = "Athletes";
}
