using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Core.Engine.Services.SportProfiles;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Core.Engine.Commands.Sports.GetSportCatalog;

/// <summary>
/// The sport catalogue, for everyone (guests too). While the computation cache is loading it answers 503
/// <c>CatalogNotReady</c> (retry), never an empty list. With G2-C2, each sport and position also says what it uses
/// (levels only: never formulas, variable values or sensitivities); <c>profilesReady</c> is false until that is
/// worked out, and then every <c>uses</c> is null.
/// </summary>
[AllowAnonymous]
public class GetSportCatalogHandler(
    IUserContext userContext,
    ISportCatalogService sportCatalogService,
    ISportProfileService sportProfileService)
{
    [ProducesResponseType(typeof(OperationErrorResult), 503)]
    public Task<SportCatalogDto> Handle(GetSportCatalogRequest request)
    {
        var catalog = sportCatalogService.Get(userContext.IsAuthenticated);

        return Task.FromResult(new SportCatalogDto
        {
            Total = catalog.Total,
            ProfilesReady = sportProfileService.IsReady,
            Sports = [.. catalog.Sports.Select(x =>
            {
                var profile = sportProfileService.ForSport(x);
                return new SportCatalogSportDto
                {
                    Key = x.Key,
                    Slug = x.Slug,
                    Computation = x.Computation,
                    Requires = [.. x.Requires],
                    Uses = UsesOf(profile),
                    CountsMost = profile is null ? null : [.. profile.CountsMost],
                    Positions = [.. x.Positions.Select(p =>
                    {
                        var positionProfile = sportProfileService.Find(p.Key);
                        return new SportCatalogPositionDto
                        {
                            Key = p.Key,
                            Slug = p.Slug,
                            Requires = [.. p.Requires],
                            Uses = UsesOf(positionProfile),
                            CountsMost = positionProfile is null ? null : [.. positionProfile.CountsMost],
                        };
                    })],
                };
            })],
        });
    }

    private static SportUseDto[]? UsesOf(SportProfile? profile)
        => profile is null ? null : [.. profile.Uses.Select(x => new SportUseDto { Measure = x.Measure, Level = x.Level })];
}
