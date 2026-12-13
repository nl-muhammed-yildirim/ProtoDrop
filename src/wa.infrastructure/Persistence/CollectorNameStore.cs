using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Collections;

namespace wa.infrastructure.Persistence;

/// <summary>US-068-01: <see cref="ICollectorNameStore"/> over <see cref="WaDbContext"/>; the email is compared here and never handed out.</summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class CollectorNameStore(IDbContextFactory<WaDbContext> factory) : ICollectorNameStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<string?> FindPublicNameAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var row = await db.Set<AppUser>().AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.DisplayName, u.Email, Deleted = u.DeletedAtUtc != null })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : PublicCollectorName.Resolve(row.DisplayName, row.Email, row.Deleted);
    }
}
