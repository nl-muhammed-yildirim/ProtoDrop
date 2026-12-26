using System.Security.Cryptography;
using System.Text;

namespace wa.domain;

/// <summary>T-033-01-02 (D-40): how long an ended document is kept, and the keys of the markers that remember a deleted one (EC-033-3).</summary>
public static class DocumentRetention
{
    /// <summary>DOCUMENT_RETENTION_DAYS (D-40): days a completed, declined or voided document is kept; same for all plans.</summary>
    public const int Days = 90;

    /// <summary><see cref="Days"/> as a time span.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromDays(Days);

    /// <summary>A document that ended at or before this instant is due for deletion.</summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns><paramref name="nowUtc"/> minus <see cref="Period"/>.</returns>
    public static DateTime CutoffUtc(DateTime nowUtc) => nowUtc - Period;

    /// <summary>Start of the marker keys of one personal link.</summary>
    /// <param name="linkId">The document's public link id.</param>
    /// <returns>The key prefix.</returns>
    public static string LinkExpiredKeyPrefix(string linkId) => $"document-expired:{linkId}:";

    /// <summary>Marker key that lets a personal link of a deleted completed document answer 410.</summary>
    /// <param name="linkId">The document's public link id.</param>
    /// <param name="documentId">The deleted document.</param>
    /// <returns>The <see cref="JobRun.JobKey"/> value.</returns>
    public static string LinkExpiredKey(string linkId, Guid documentId) => $"{LinkExpiredKeyPrefix(linkId)}{documentId:n}";

    /// <summary>Marker key that lets the former owner of a deleted completed document get 410. Hashed because two ids do not fit in JobKey VARCHAR(64).</summary>
    /// <param name="documentId">The deleted document.</param>
    /// <param name="ownerId">The user who owned it.</param>
    /// <returns>The <see cref="JobRun.JobKey"/> value.</returns>
    public static string OwnerExpiredKey(Guid documentId, Guid ownerId) =>
        "document-expired-owner:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes($"{documentId:n}{ownerId:n}")))[..32];
}
