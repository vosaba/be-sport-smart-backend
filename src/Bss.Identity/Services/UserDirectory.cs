using Bss.Identity.Models;
using Bss.Infrastructure.Email.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Bss.Identity.Services;

/// <summary>Email addresses by user id, read at send time (G5-C2). Never log what it returns.</summary>
internal sealed class UserDirectory(UserManager<ApplicationUser> users) : IUserDirectory
{
    public async Task<IReadOnlyDictionary<Guid, string>> GetEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var ids = userIds.Distinct().ToList();
        var rows = await users.Users
            .Where(x => ids.Contains(x.Id) && x.Email != null && x.Email != string.Empty)
            .Select(x => new { x.Id, x.Email })
            .ToListAsync(ct);

        return rows.ToDictionary(x => x.Id, x => x.Email!);
    }
}
