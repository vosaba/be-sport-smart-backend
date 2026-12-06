namespace Bss.Identity.Dto;

public class UserInfo
{
    /// <summary>The account's id (the frontend keys its per-parent localStorage with it).</summary>
    public Guid UserId { get; init; }

    public string? Email { get; init; } = string.Empty;

    public string? UserName { get; init; } = string.Empty;

    public string[] Roles { get; init; } = [];
}