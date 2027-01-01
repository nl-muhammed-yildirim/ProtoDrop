using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Auth;
using wa.domain;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence;

/// <summary>
/// T-008-01: thin adapter over WaDbContext implementing IAppUserStore — the only DB surface signup needs.
/// Registered as a singleton; opens a fresh WaDbContext per call (CHORE-dbcontext-lifetime).
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class AppUserStore(IDbContextFactory<WaDbContext> factory) : IAppUserStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<AppUser?> FindByEmailAsync(string lowercasedEmail, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AppUser>().AsNoTracking().FirstOrDefaultAsync(u => u.Email == lowercasedEmail, ct);
    }

    /// <inheritdoc />
    public async Task CreateAsync(AppUser user, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        db.Set<AppUser>().Add(user);
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    /// <remarks>T-008-06: session-user read — soft-deleted rows are treated as unknown (endpoint 13 → 404 NOT_FOUND). Untracked, see FindByEmailAsync.</remarks>
    public async Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AppUser>().AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAtUtc == null, ct);
    }

    /// <inheritdoc />
    /// <remarks>T-008-06 (FR-008-4): partial profile update — null arguments are left alone; empty displayName falls back to the email local part.</remarks>
    public async Task UpdateProfileAsync(Guid userId, string? displayName, string? theme, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var user = await db.Set<AppUser>().FirstAsync(u => u.Id == userId, ct); // caller pre-checked via GetByIdAsync (no-row → 404 before this runs)
        if (displayName is not null)
        {
            var trimmed = displayName.Trim();
            user.DisplayName = string.IsNullOrEmpty(trimmed)
                ? user.Email.Split('@')[0]   // US-008-04 alternative flow: fallback to the email local part — never a blank "From:"
                : trimmed;
        }
        if (theme is not null)
            user.Theme = theme;              // caller validated against system/light/dark before this runs
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmEmailAndClearPasswordAsync(Guid userId, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [DeletedAtUtc] IS NULL AND [DeprovisionedAtUtc] IS NULL", userId)
            .FirstOrDefaultAsync(ct);
        if (user is null) return false;

        // D-55: only the step that moves EmailConfirmed from false to true claims a SCIM-created account (D12: the source goes back to NULL).
        var claim = !user.EmailConfirmed && user.ProvisioningSource == ProvisioningSource.Scim;
        user.EmailConfirmed = true;
        user.PasswordHash = null;
        user.SessionsValidAfterUtc = nowUtc;
        if (claim) user.ProvisioningSource = null;
        await db.SaveChangesAsync(ct);
        if (claim)
        {
            await db.Set<ScimUser>()
                .Where(s => s.AppUserId == userId && s.Ownership == ScimOwnership.Created)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Ownership, ScimOwnership.Linked).SetProperty(x => x.UpdatedAtUtc, nowUtc), ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public async Task<DateTime?> GetSessionsValidAfterUtcAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var row = await db.Set<AppUser>().AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.SessionsValidAfterUtc, u.DeprovisionedAtUtc, u.DeletedAtUtc })
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        // T-039-01 fix round 4: a SCIM-deprovisioned or soft-deleted account accepts no session at all, including one minted in the window between a
        // sign-in's read and a deprovision commit. An epoch in the far future revokes every token through the one existing rule, in the same read.
        return row.DeprovisionedAtUtc is not null || row.DeletedAtUtc is not null ? DateTime.MaxValue : row.SessionsValidAfterUtc;
    }

    /// <inheritdoc />
    /// <remarks>T-008-06 / FR-008-8: soft-delete + transfer re-home in ONE transaction (mirrors ExpiryDeletionStore's idiom); US-047-02 adds the pending Erasure marker to the same transaction.</remarks>
    public async Task<bool> SoftDeleteWithReHomeAsync(Guid userId, DateTime deletedAtUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // Mirror ExpiryDeletionStore.DeleteTransfersAsync's idiom EXACTLY: await using tx, CommitAsync at the end — no try/catch.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // 1. Soft-delete the user row (30-day operator undo window — hard delete is P1 admin; US-008-06 edge case).
        var updatedUsers = await db.Set<AppUser>()
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAtUtc, deletedAtUtc), ct);

        // 2. Re-home owned transfers: Status IN (0,1,3) — drafts/active/download-limit go anonymous; expired (2) rows
        //    die via the f-delete-transfers job anyway (Status values verified verbatim in Transfer.cs). SenderName is
        //    a snapshot column — never touched here (FR-002-4).
        var reHomed = await TransferReHome.AnonymizeOwnedTransfersAsync(db, userId, orgId: null, ct);

        // 3. US-047-02 (FR-047-5): erasure marker, keyed on the userId — never the email (EC-047-5). Raw SQL bypasses the
        //    change tracker (ExpiryStore idiom); the guard keeps the first deletion's row in a concurrent-DELETE race (EC-047-3).
        if (updatedUsers > 0)
        {
            await db.Database.ExecuteSqlRawAsync(
                "IF NOT EXISTS (SELECT 1 FROM [Erasure] WHERE [AppUserId] = {0}) " +
                "INSERT INTO [Erasure] ([AppUserId], [DeletedAtUtc], [ReHomedTransferCount]) VALUES ({0}, {1}, {2})",
                [userId, deletedAtUtc, reHomed], ct);
        }

        await tx.CommitAsync(ct);
        return updatedUsers > 0; // false only in the race where a concurrent DELETE already committed — handler maps to the same not-found shape
    }
}
