using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>US-040-02 (TA-6.1): <see cref="IOrgInviteExpiryStore"/> over <see cref="WaDbContext"/> - the DB surface of f-org-invite-expire. Opens a fresh context per call.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
public sealed class OrgInviteExpiryStore(IDbContextFactory<WaDbContext> factory, TimeProvider timeProvider) : IOrgInviteExpiryStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    public async Task<bool> TryClaimAsync(DateTime windowStart, DateTime lockUntil, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO [JobRun] ([JobKey], [RunAtUtc], [LockUntilUtc]) VALUES ({0}, {1}, {2})",
                [OrgInvite.ExpireJobKey, windowStart, lockUntil], ct);
            return true;
        }
        catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
        {
            return false; // another instance claimed this window
        }
    }

    /// <inheritdoc />
    /// <remarks>An ended invite is closed by setting <see cref="AuthToken.RedeemedAtUtc"/> to its own end, so "expired" stays readable later (no join row, closed at the end instant).</remarks>
    public async Task<int> CloseExpiredAsync(DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AuthToken>()
            .Where(t => t.Purpose == AuthToken.OrgInvitePurpose && t.RedeemedAtUtc == null && t.ExpiresAtUtc < nowUtc)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RedeemedAtUtc, t => t.ExpiresAtUtc), ct);
    }

    /// <inheritdoc />
    public async Task CompleteClaimAsync(DateTime windowStart, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var jobRun = await db.Set<JobRun>().FindAsync([OrgInvite.ExpireJobKey, windowStart], ct);
        if (jobRun is not null)
        {
            jobRun.FinishedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }
}
