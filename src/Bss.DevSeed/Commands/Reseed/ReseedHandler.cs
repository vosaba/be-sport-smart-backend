using Bss.DevSeed.Services;
using Bss.Infrastructure.Errors.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bss.DevSeed.Commands.Reseed;

/// <summary>
/// Dev only (registered in Development and Testing; refuses unless DevSeed:Enabled): deletes the seed accounts with
/// everything every module keeps for them and creates them again dated from today, so the designs' states
/// ("only Ava is due") hold. Passwords stay as in the credentials file. The caller's session ends if the caller is
/// the seed staff account (it is created again).
/// </summary>
[Authorize(Roles = "Admin")]
public class ReseedHandler(DevSeedGate gate, DevSeedRunner runner)
{
    public const string DevSeedOff = "DevSeedOff";

    [ProducesResponseType(typeof(ReseedResponse), 200)]
    [ProducesResponseType(typeof(OperationErrorResult), 400)]
    public async Task<ReseedResponse> Handle(ReseedRequest request)
    {
        if (!gate.IsOpen)
        {
            throw new OperationException("The dev seed is off.", DevSeedOff);
        }

        var context = await runner.RunAsync(reseed: true, CancellationToken.None);
        return new ReseedResponse
        {
            SeedDay = context.Today,
            ParentUserId = context.ParentUserId,
            SecondParentUserId = context.SecondParentUserId,
            StaffUserId = context.StaffUserId,
            Athletes = context.Athletes.ToDictionary(x => x.Key, x => x.Value.Id),
        };
    }
}
