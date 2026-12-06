using Bss.Core.Engine.Dto;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Infrastructure.Identity.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.Core.Engine.Commands.Sports.GetSportCatalog;

/// <summary>
/// The sport catalogue, for everyone (guests too). While the computation cache is loading it answers 503
/// <c>CatalogNotReady</c> (retry), never an empty list.
/// </summary>
[AllowAnonymous]
public class GetSportCatalogHandler(IUserContext userContext, ISportCatalogService sportCatalogService)
{
    [ProducesResponseType(typeof(OperationErrorResult), 503)]
    public Task<SportCatalogDto> Handle(GetSportCatalogRequest request)
    {
        var catalog = sportCatalogService.Get(userContext.IsAuthenticated);

        return Task.FromResult(new SportCatalogDto
        {
            Total = catalog.Total,
            Sports = [.. catalog.Sports.Select(x => new SportCatalogSportDto
            {
                Key = x.Key,
                Slug = x.Slug,
                Computation = x.Computation,
                Requires = [.. x.Requires],
                Positions = [.. x.Positions.Select(p => new SportCatalogPositionDto
                {
                    Key = p.Key,
                    Slug = p.Slug,
                    Requires = [.. p.Requires],
                })],
            })],
        });
    }
}
