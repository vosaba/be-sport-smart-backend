using Bss.Core.Bl.Configuration;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.ComputationRequirements;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Core.Engine.Services.SportCatalog;

public static class SportCatalogErrorCodes
{
    /// <summary>503, retryable: the computation cache isn't loaded yet (the first seconds after a start).</summary>
    public const string CatalogNotReady = "CatalogNotReady";
}

/// <summary>
/// The sport catalogue (01-base B4), built from the computation cache and kept until the cache or the requirements
/// change. The Sport computations in it are the ones the caller may run (<see cref="Computation.IsExecutableByUser"/>,
/// the rule evaluation uses), so catalogue and results can't drift.
/// </summary>
public interface ISportCatalogService
{
    /// <summary>False while the computation cache is empty (the first seconds after a start).</summary>
    bool IsReady { get; }

    /// <summary>The catalogue for a signed-in or anonymous caller.</summary>
    /// <exception cref="NotReadyException"><see cref="SportCatalogErrorCodes.CatalogNotReady"/>: never an empty catalogue.</exception>
    Catalog Get(bool isSignedIn);

    /// <summary>Drops the built catalogue; the next <see cref="Get"/> builds it again from the caches.</summary>
    void Invalidate();
}

internal sealed class SportCatalogService(
    ILocalCacheCollection<Computation> computationCache,
    IComputationRequirementService requirementService,
    IOptions<CoreSportsConfiguration> sportsConfiguration,
    ILogger<SportCatalogService> logger)
    : ISportCatalogService
{
    private readonly object _lock = new();
    private volatile Catalog? _signedIn;
    private volatile Catalog? _anonymous;

    public bool IsReady => !computationCache.IsEmpty;

    public Catalog Get(bool isSignedIn)
    {
        var catalog = isSignedIn ? _signedIn : _anonymous;
        if (catalog is not null)
        {
            return catalog;
        }

        if (computationCache.IsEmpty)
        {
            throw NotReady();
        }

        lock (_lock)
        {
            catalog = isSignedIn ? _signedIn : _anonymous;
            if (catalog is null)
            {
                catalog = Build(isSignedIn);
                if (catalog.Total == 0)
                {
                    // Not kept: an empty catalogue is never served.
                    throw NotReady();
                }

                if (isSignedIn)
                {
                    _signedIn = catalog;
                }
                else
                {
                    _anonymous = catalog;
                }
            }

            return catalog;
        }
    }

    public void Invalidate()
    {
        lock (_lock)
        {
            _signedIn = null;
            _anonymous = null;
        }
    }

    private Catalog Build(bool isSignedIn)
    {
        var sports = computationCache.GetAll()
            .Where(x => x.Type == ComputationType.Sport && x.IsExecutableByUser(isSignedIn))
            .ToList();

        var templateNames = sportsConfiguration.Value.SportFormulaTemplateNames.Values.ToHashSet(StringComparer.Ordinal);

        var catalog = SportCatalogBuilder.Build(
            sports,
            requirementService.GetCheckedMeasureRequirements,
            templateNames,
            message => logger.LogWarning("{Message}", message));

        logger.LogInformation(
            "Sport catalogue built ({Audience}): {Rows} rows from {Entries} sport entries.",
            isSignedIn ? "signed in" : "anonymous", catalog.Total, sports.Count);

        return catalog;
    }

    private static NotReadyException NotReady()
        => new("The sport catalogue is not ready yet; try again in a moment.", SportCatalogErrorCodes.CatalogNotReady);
}
