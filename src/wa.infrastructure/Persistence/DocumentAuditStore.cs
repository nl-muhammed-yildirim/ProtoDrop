using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-032-01: <see cref="IDocumentAuditStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class DocumentAuditStore(IDbContextFactory<WaDbContext> factory) : IDocumentAuditStore
{
    // AC-032-5: one atomic statement. UPDLOCK + HOLDLOCK take a key-range lock on IX_Audit_Doc, so parallel opens cannot both insert.
    private const string InsertViewIfNew = """
        INSERT INTO dbo.AuditEntry (DocumentId, [Type], ActorEmail, IpHash, UserAgentFamily, AtUtc, MetaJson)
        SELECT @d, @type, @actor, @ip, @ua, @at, @meta
        WHERE NOT EXISTS (
            SELECT 1 FROM dbo.AuditEntry WITH (UPDLOCK, HOLDLOCK)
            WHERE DocumentId = @d AND [Type] = 0 AND AtUtc > @windowStart
              AND ISNULL(JSON_VALUE(MetaJson, '$.recipientId'), '') = @key)
        """;

    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> TryAddViewAsync(AuditEntry viewed, Guid? recipientId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(viewed);
        if (viewed.Type != AuditEntryType.Viewed)
            throw new ArgumentException("Only a Viewed entry can be added here.", nameof(viewed));

        object[] parameters =
        [
            new SqlParameter("@d", SqlDbType.UniqueIdentifier) { Value = viewed.DocumentId },
            new SqlParameter("@type", SqlDbType.TinyInt) { Value = viewed.Type },
            new SqlParameter("@actor", SqlDbType.VarChar, AuditEntry.ActorEmailMaxLength) { Value = (object?)viewed.ActorEmail ?? DBNull.Value },
            new SqlParameter("@ip", SqlDbType.VarChar, AuditEntry.HashMaxLength) { Value = (object?)viewed.IpHash ?? DBNull.Value },
            new SqlParameter("@ua", SqlDbType.VarChar, AuditEntry.HashMaxLength) { Value = (object?)viewed.UserAgentFamily ?? DBNull.Value },
            new SqlParameter("@at", SqlDbType.DateTime2) { Value = viewed.AtUtc },
            new SqlParameter("@meta", SqlDbType.NVarChar, -1) { Value = (object?)viewed.MetaJson ?? DBNull.Value },
            new SqlParameter("@windowStart", SqlDbType.DateTime2) { Value = viewed.AtUtc - AuditEntry.ViewDedupWindow },
            new SqlParameter("@key", SqlDbType.VarChar, 32) { Value = recipientId?.ToString("n") ?? "" },
        ];

        await using var db = await _factory.CreateDbContextAsync(ct);
        var rows = await db.Database.ExecuteSqlRawAsync(InsertViewIfNew, parameters, ct);
        return rows == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEntry>> ListByDocumentAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<AuditEntry>().AsNoTracking()
            .Where(e => e.DocumentId == documentId)
            .OrderBy(e => e.AtUtc).ThenBy(e => e.Id)
            .ToListAsync(ct);
    }
}
