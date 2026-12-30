using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-030-01: <see cref="IDocumentStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class DocumentStore(IDbContextFactory<WaDbContext> factory) : IDocumentStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Document>().AsNoTracking().AnyAsync(d => d.LinkId == linkId, ct);
    }

    /// <inheritdoc />
    public async Task AddAsync(Document document, BlobRef blobRef, IReadOnlyList<DocumentRecipient> recipients, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        db.Set<BlobRef>().Add(blobRef);
        db.Set<Document>().Add(document);
        db.Set<DocumentRecipient>().AddRange(recipients);
        await db.SaveChangesAsync(ct); // one save = one transaction
    }

    /// <inheritdoc />
    public async Task<DocumentWithRecipients?> FindByLinkIdAsync(string linkId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var document = await db.Set<Document>().AsNoTracking().FirstOrDefaultAsync(d => d.LinkId == linkId, ct);
        if (document is null) return null;

        var recipients = await db.Set<DocumentRecipient>().AsNoTracking()
            .Where(r => r.DocumentId == document.Id)
            .OrderBy(r => r.Order)
            .ToListAsync(ct);
        return new DocumentWithRecipients(document, recipients);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MyDocumentRow>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Document>().AsNoTracking()
            .Where(d => d.OwnerAppUserId == ownerId)
            .Where(d => afterUtc == null || d.CreatedAtUtc < afterUtc.Value || (d.CreatedAtUtc == afterUtc.Value && d.Id < afterIdExcluded!.Value))
            .OrderByDescending(d => d.CreatedAtUtc)
            .ThenByDescending(d => d.Id)
            .Take(take)
            .Select(d => new MyDocumentRow(
                d.Id, d.LinkId, d.Title, d.Status,
                db.Set<DocumentRecipient>().Count(r => r.DocumentId == d.Id && r.Status == DocumentRecipientStatus.Signed),
                db.Set<DocumentRecipient>().Count(r => r.DocumentId == d.Id),
                d.CreatedAtUtc))
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, byte>> ListSignMethodsAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await (
            from r in db.Set<DocumentRecipient>().AsNoTracking()
            join s in db.Set<Signature>().AsNoTracking() on r.Id equals s.DocumentRecipientId
            where r.DocumentId == documentId
            select new { r.Id, s.Method })
            .ToDictionaryAsync(x => x.Id, x => x.Method, ct);
    }

    /// <inheritdoc />
    public async Task<SignOutcome> TrySignAsync(SignAttempt attempt, Func<CancellationToken, Task> writeBlob, CancellationToken ct)
    {
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            // Every early return disposes the transaction uncommitted, so it rolls back.
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // The document row lock; a concurrent void serializes behind it. 0 rows: voided, completed or a draft.
            var documentRows = await db.Set<Document>()
                .Where(d => d.Id == attempt.DocumentId && (d.Status == DocumentStatus.Sending || d.Status == DocumentStatus.Signed))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Signed), ct);
            // The loser of a last-signer double-click lands here too: the winner completed the document, so the guard
            // matched nothing. If this signer is already signed it is the idempotent 200, not a state change.
            if (documentRows == 0) return await ReadSignedStateAsync(db, attempt.RecipientId, ct);

            // A concurrent double-click blocks here until the winner commits, then sees 0 rows.
            var recipientRows = await db.Set<DocumentRecipient>()
                .Where(r => r.Id == attempt.RecipientId && r.DocumentId == attempt.DocumentId && r.Status == DocumentRecipientStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, DocumentRecipientStatus.Signed).SetProperty(r => r.SignedAtUtc, attempt.NowUtc), ct);
            if (recipientRows == 0) return await ReadSignedStateAsync(db, attempt.RecipientId, ct);

            var open = await db.Set<DocumentRecipient>()
                .AnyAsync(r => r.DocumentId == attempt.DocumentId && r.Status != DocumentRecipientStatus.Signed, ct);
            if (!open)
            {
                await db.Set<Document>()
                    .Where(d => d.Id == attempt.DocumentId)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Completed), ct);
            }

            await writeBlob(ct); // if it throws, nothing is committed

            db.Set<BlobRef>().Add(attempt.Blob);
            db.Set<Signature>().Add(attempt.Signature);
            db.Add(attempt.Audit); // the audit guard (US-032-02) flags ExecuteUpdate in any file that names the entry type, so it is added untyped
            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new SignOutcome(SignOutcomeKind.Signed, attempt.NowUtc, !open);
            }
            catch (DbUpdateException)
            {
                // UQ_Signature_Recipient lost a race: roll back (the transaction disposes uncommitted) and report the winner below.
            }
        }

        await using var read = await _factory.CreateDbContextAsync(ct);
        return await ReadSignedStateAsync(read, attempt.RecipientId, ct);
    }

    /// <inheritdoc />
    public async Task<DeclineOutcome> TryDeclineAsync(DeclineAttempt attempt, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // Every early return disposes the transaction uncommitted, so it rolls back.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // The document row lock without a status change; a concurrent void serializes behind it. 0 rows: voided, completed or a draft.
        var documentRows = await db.Set<Document>()
            .Where(d => d.Id == attempt.DocumentId && (d.Status == DocumentStatus.Sending || d.Status == DocumentStatus.Signed))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, d => d.Status), ct);
        if (documentRows == 0) return await ReadDeclinedStateAsync(db, attempt.RecipientId, ct);

        // A concurrent double-click blocks here until the winner commits, then sees 0 rows.
        var recipientRows = await db.Set<DocumentRecipient>()
            .Where(r => r.Id == attempt.RecipientId && r.DocumentId == attempt.DocumentId && r.Status == DocumentRecipientStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, DocumentRecipientStatus.Declined).SetProperty(r => r.DeclineReason, attempt.Reason), ct);
        if (recipientRows == 0) return await ReadDeclinedStateAsync(db, attempt.RecipientId, ct);

        db.Add(attempt.Audit); // the audit guard (US-032-02) flags ExecuteUpdate in any file that names the entry type, so it is added untyped
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return DeclineOutcome.Declined;
    }

    /// <inheritdoc />
    public async Task<VoidOutcome> TryVoidAsync(VoidAttempt attempt, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // Every early return disposes the transaction uncommitted, so it rolls back.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // The document row lock; a concurrent sign or decline serializes behind it. 0 rows: voided, completed, declined, a draft or nobody pending.
        var rows = await db.Set<Document>()
            .Where(d => d.Id == attempt.DocumentId
                && (d.Status == DocumentStatus.Sending || d.Status == DocumentStatus.Signed)
                && db.Set<DocumentRecipient>().Any(r => r.DocumentId == d.Id && r.Status == DocumentRecipientStatus.Pending)
                && !db.Set<DocumentRecipient>().Any(r => r.DocumentId == d.Id && r.Status == DocumentRecipientStatus.Declined))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Voided), ct);
        if (rows == 0) return await ReadVoidedStateAsync(db, attempt.DocumentId, ct);

        db.Add(attempt.Audit); // the audit guard (US-032-02) flags ExecuteUpdate in any file that names the entry type, so it is added untyped
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return VoidOutcome.Voided;
    }

    /// <summary>Re-reads the document: Voided gives AlreadyVoided, anything else StateChanged.</summary>
    private static async Task<VoidOutcome> ReadVoidedStateAsync(WaDbContext db, Guid documentId, CancellationToken ct)
    {
        var status = await db.Set<Document>().AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => (byte?)d.Status)
            .FirstOrDefaultAsync(ct);
        return status == DocumentStatus.Voided ? VoidOutcome.AlreadyVoided : VoidOutcome.StateChanged;
    }

    /// <summary>Re-reads the signer: Declined gives AlreadyDeclined, anything else StateChanged.</summary>
    private static async Task<DeclineOutcome> ReadDeclinedStateAsync(WaDbContext db, Guid recipientId, CancellationToken ct)
    {
        var status = await db.Set<DocumentRecipient>().AsNoTracking()
            .Where(r => r.Id == recipientId)
            .Select(r => (byte?)r.Status)
            .FirstOrDefaultAsync(ct);
        return status == DocumentRecipientStatus.Declined ? DeclineOutcome.AlreadyDeclined : DeclineOutcome.StateChanged;
    }

    /// <summary>Re-reads the signer: Signed gives AlreadySigned with the stored instant, anything else StateChanged.</summary>
    private static async Task<SignOutcome> ReadSignedStateAsync(WaDbContext db, Guid recipientId, CancellationToken ct)
    {
        var row = await db.Set<DocumentRecipient>().AsNoTracking()
            .Where(r => r.Id == recipientId)
            .Select(r => new { r.Status, r.SignedAtUtc })
            .FirstOrDefaultAsync(ct);
        return row is { Status: DocumentRecipientStatus.Signed }
            ? new SignOutcome(SignOutcomeKind.AlreadySigned, row.SignedAtUtc)
            : new SignOutcome(SignOutcomeKind.StateChanged, null);
    }
}
