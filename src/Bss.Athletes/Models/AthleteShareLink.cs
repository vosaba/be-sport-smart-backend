namespace Bss.Athletes.Models;

/// <summary>
/// A read-only link to one athlete's card (G6-C5), for the athlete themselves (a teen) to open without signing in.
/// Only the SHA-256 of the code is stored (<see cref="CodeHash"/>): the code itself is shown once, to the parent who
/// creates the link, and never again. At most one active link per athlete (<see cref="RevokedAt"/> null; a partial
/// unique index). Turned-off links stay as rows with <see cref="RevokedAt"/> set (for "download my data"); their hash
/// never matches again. The link goes with its athlete (cascade).
/// </summary>
public class AthleteShareLink
{
    // For EF Core.
    private AthleteShareLink()
    {
    }

    public AthleteShareLink(Guid athleteId, byte[] codeHash, DateTime now)
    {
        Id = Guid.NewGuid();
        AthleteId = athleteId;
        CodeHash = codeHash;
        CreatedAt = StoredTime.Of(now);
    }

    public Guid Id { get; private set; }

    public Guid AthleteId { get; private set; }

    /// <summary>SHA-256 of the code's 22 ASCII characters (32 bytes); unique. Never logged, never exported.</summary>
    public byte[] CodeHash { get; private set; } = [];

    public DateTime CreatedAt { get; private set; }

    /// <summary>When the parent turned the link off (or replaced it with a new one); null while it works.</summary>
    public DateTime? RevokedAt { get; private set; }

    public bool IsActive => RevokedAt is null;

    public void Revoke(DateTime now) => RevokedAt ??= StoredTime.Of(now);
}
