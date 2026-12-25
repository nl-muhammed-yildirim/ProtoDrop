using wa.domain.Privacy;

namespace wa.domain;

/// <summary>
/// One append-only audit row of a document: who did what and when (F-SGN-003, FR-032-1). TA-3.2 addition: dbo.AuditEntry.
/// Hook contract for the writing tasks:
/// <list type="bullet">
/// <item>Sign (T-031-01): the store method that inserts the Signature row also adds <see cref="Signed"/> in the same <c>SaveChangesAsync</c> (one save = one transaction, AC-032-2).</item>
/// <item>Decline (T-031-03): the same, with <see cref="Declined"/>.</item>
/// <item>Void (T-030-04): <see cref="Voided"/> goes in the same save as the status change (AC-032-4).</item>
/// <item>Signer page read (T-031-04 / T-031-01): call <c>DocumentAuditRecorder.RecordViewAsync</c> while the page renders (AC-032-1, AC-032-5).</item>
/// </list>
/// <para>
/// Append-only (US-032-02): the API has no update or delete path for audit rows, and EF treats every column as read-only after save.
/// Rows are removed only at the sanctioned sites: the D-40 retention purge (#486) and the EC-032-4 signer erasure (found by the
/// (recipientId, type) key in <see cref="MetaJson"/>). A DBA-level delete is the operator escape hatch. Hash-chaining is future work:
/// "immutable" here means convention plus guards, not a cryptographic proof.
/// </para>
/// </summary>
public class AuditEntry
{
    /// <summary>Maximum length of <see cref="ActorEmail"/> (same as the signer address).</summary>
    public const int ActorEmailMaxLength = 320;

    /// <summary>Maximum length of <see cref="IpHash"/> and <see cref="UserAgentFamily"/>.</summary>
    public const int HashMaxLength = 64;

    /// <summary>Per recipient, at most one Viewed row per this window (FR-032-2).</summary>
    public static readonly TimeSpan ViewDedupWindow = TimeSpan.FromHours(24);

    /// <summary>Primary key (BIGINT IDENTITY).</summary>
    public long Id { get; set; }

    /// <summary>The document this entry belongs to.</summary>
    public Guid DocumentId { get; set; }

    /// <summary>See <see cref="AuditEntryType"/>.</summary>
    public byte Type { get; set; }

    /// <summary>The actor's email; null for an anonymous view. PII (TA-9.4).</summary>
    [Pii]
    public string? ActorEmail { get; set; }

    /// <summary>HMAC of the client IP; null when the IP is unknown.</summary>
    [NotPii("HMAC-SHA256 of the IP keyed by Wa:Jwt:Secret (TA-9.4) - never the raw IP")]
    public string? IpHash { get; set; }

    /// <summary>Browser family only, never the raw User-Agent.</summary>
    public string? UserAgentFamily { get; set; }

    /// <summary>UTC instant of the event.</summary>
    public DateTime AtUtc { get; set; }

    /// <summary>JSON meta; <c>{"recipientId":"&lt;32 hex&gt;"}</c> when the entry belongs to a recipient.</summary>
    public string? MetaJson { get; set; }

    /// <summary>True when an earlier view still blocks a new one (FR-032-2, AC-032-5).</summary>
    /// <param name="earlierUtc">Instant of the earlier view.</param>
    /// <param name="nowUtc">Instant of the new view.</param>
    /// <returns><see langword="true"/> when less than <see cref="ViewDedupWindow"/> has passed.</returns>
    public static bool IsWithinViewWindow(DateTime earlierUtc, DateTime nowUtc) => nowUtc - earlierUtc < ViewDedupWindow;

    /// <summary>The <see cref="MetaJson"/> value for a recipient.</summary>
    /// <param name="recipientId">The recipient id; null for an anonymous entry.</param>
    /// <returns>The JSON, or null.</returns>
    public static string? RecipientMeta(Guid? recipientId) =>
        recipientId is { } id ? $"{{\"recipientId\":\"{id:n}\"}}" : null;

    /// <summary>Builds a Viewed entry.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="recipientId">The viewing recipient; null for an anonymous view.</param>
    /// <param name="actorEmail">The recipient address; null for an anonymous view.</param>
    /// <param name="ipHash">HMAC of the IP; null when unknown (EC-032-1).</param>
    /// <param name="userAgentFamily">Browser family.</param>
    /// <param name="atUtc">UTC instant.</param>
    /// <returns>The new entry.</returns>
    public static AuditEntry Viewed(Guid documentId, Guid? recipientId, string? actorEmail, string? ipHash, string? userAgentFamily, DateTime atUtc) =>
        Build(AuditEntryType.Viewed, documentId, actorEmail, ipHash, userAgentFamily, atUtc, RecipientMeta(recipientId));

    /// <summary>Builds a Signed entry.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="recipientId">The signer.</param>
    /// <param name="actorEmail">The signer address.</param>
    /// <param name="ipHash">HMAC of the IP; null when unknown.</param>
    /// <param name="userAgentFamily">Browser family.</param>
    /// <param name="atUtc">UTC instant.</param>
    /// <returns>The new entry.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Spec audit type name (FR-032-1); not a type reference.")]
    public static AuditEntry Signed(Guid documentId, Guid recipientId, string actorEmail, string? ipHash, string? userAgentFamily, DateTime atUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorEmail);
        return Build(AuditEntryType.Signed, documentId, actorEmail, ipHash, userAgentFamily, atUtc, RecipientMeta(recipientId));
    }

    /// <summary>Builds a Declined entry.</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="recipientId">The signer.</param>
    /// <param name="actorEmail">The signer address.</param>
    /// <param name="ipHash">HMAC of the IP; null when unknown.</param>
    /// <param name="userAgentFamily">Browser family.</param>
    /// <param name="atUtc">UTC instant.</param>
    /// <returns>The new entry.</returns>
    public static AuditEntry Declined(Guid documentId, Guid recipientId, string actorEmail, string? ipHash, string? userAgentFamily, DateTime atUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorEmail);
        return Build(AuditEntryType.Declined, documentId, actorEmail, ipHash, userAgentFamily, atUtc, RecipientMeta(recipientId));
    }

    /// <summary>Builds a Voided entry (AC-032-4).</summary>
    /// <param name="documentId">The document.</param>
    /// <param name="senderEmail">The owner's address.</param>
    /// <param name="atUtc">UTC instant.</param>
    /// <returns>The new entry.</returns>
    public static AuditEntry Voided(Guid documentId, string senderEmail, DateTime atUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(senderEmail);
        return Build(AuditEntryType.Voided, documentId, senderEmail, null, null, atUtc, null);
    }

    private static AuditEntry Build(byte type, Guid documentId, string? actorEmail, string? ipHash, string? userAgentFamily, DateTime atUtc, string? meta) => new()
    {
        DocumentId = documentId,
        Type = type,
        ActorEmail = actorEmail,
        IpHash = ipHash,
        UserAgentFamily = userAgentFamily,
        AtUtc = atUtc,
        MetaJson = meta,
    };
}
