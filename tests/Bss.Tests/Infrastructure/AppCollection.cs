// Hangfire keeps global static state, so two app hosts must never run at once: test collections run one
// after the other, and each collection shares one factory.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Bss.Tests.Infrastructure;

/// <summary>Tests against the app with the made-up <see cref="TestCatalogue"/>.</summary>
[CollectionDefinition(Name)]
public sealed class AppCollection : ICollectionFixture<BssAppFactory>
{
    public const string Name = "App";
}
