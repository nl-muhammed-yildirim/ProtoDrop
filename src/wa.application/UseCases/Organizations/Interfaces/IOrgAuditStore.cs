namespace wa.application.UseCases.Organizations;

/// <summary>Persistence port for the organization audit log (US-040-03). Implemented in wa.infrastructure.Persistence.</summary>
public interface IOrgAuditStore
{
    /// <summary>Reads one page of rows, newest first (AtUtc then Id, both descending).</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="filter">The parsed filter.</param>
    /// <param name="after">Keyset position of the last row of the previous page; <see langword="null"/> for the first page.</param>
    /// <param name="take">Number of rows to return at most.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The matching rows. Actor email and details are PII (TA-9.4).</returns>
    Task<IReadOnlyList<OrgAuditRow>> GetPageAsync(Guid orgId, OrgAuditFilter filter, (DateTime AtUtc, long Id)? after, int take, CancellationToken ct);

    /// <summary>Counts the rows the filter matches and finds the highest matching id.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="filter">The parsed filter.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The organization slug, the row count and the highest matching id.</returns>
    Task<OrgAuditSnapshot> SnapshotAsync(Guid orgId, OrgAuditFilter filter, CancellationToken ct);

    /// <summary>Streams the matching rows with an id up to <paramref name="maxId"/>, newest first.</summary>
    /// <param name="orgId">The organization.</param>
    /// <param name="filter">The parsed filter.</param>
    /// <param name="maxId">Highest id to include (from <see cref="OrgAuditSnapshot.MaxId"/>).</param>
    /// <param name="take">Number of rows to return at most.</param>
    /// <param name="ct">Token that cancels the enumeration.</param>
    /// <returns>The rows, read lazily.</returns>
    IAsyncEnumerable<OrgAuditRow> StreamAsync(Guid orgId, OrgAuditFilter filter, long maxId, int take, CancellationToken ct);

    /// <summary>Inserts one audit row; the time is the database clock (EC-040-6).</summary>
    /// <param name="entry">The row to write.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the row is written.</returns>
    Task WriteAsync(OrgAuditWrite entry, CancellationToken ct);
}

/// <summary>One audit row as read for the query and the export.</summary>
/// <param name="Id">Row id.</param>
/// <param name="AtUtc">UTC instant of the action.</param>
/// <param name="ActorId">The acting user; null for system and SCIM actors.</param>
/// <param name="ActorName">Display name of the acting user, if any. PII (TA-9.4).</param>
/// <param name="ActorEmail">Effective actor: the stored copy, else the user's email. PII (TA-9.4).</param>
/// <param name="Action">Action name.</param>
/// <param name="EntityType">Kind of entity touched.</param>
/// <param name="EntityId">Id of the entity touched.</param>
/// <param name="IpHash">HMAC of the client IP.</param>
/// <param name="DetailsJson">JSON details. PII (TA-9.4).</param>
public sealed record OrgAuditRow(long Id, DateTime AtUtc, Guid? ActorId, string? ActorName, string? ActorEmail, string Action, string EntityType, Guid? EntityId, string? IpHash, string? DetailsJson);

/// <summary>What an export is about to write.</summary>
/// <param name="Slug">Organization slug.</param>
/// <param name="Count">Number of matching rows.</param>
/// <param name="MaxId">Highest matching row id; 0 when <paramref name="Count"/> is 0.</param>
public sealed record OrgAuditSnapshot(string Slug, long Count, long MaxId);

/// <summary>An audit row to insert.</summary>
/// <param name="OrgId">The organization.</param>
/// <param name="ActorId">The acting user.</param>
/// <param name="Action">Action name.</param>
/// <param name="EntityType">Kind of entity touched.</param>
/// <param name="EntityId">Id of the entity touched.</param>
/// <param name="IpHash">HMAC of the client IP; never the raw IP (TA-9.4).</param>
/// <param name="DetailsJson">JSON details; may carry PII (TA-9.4).</param>
public sealed record OrgAuditWrite(Guid OrgId, Guid ActorId, string Action, string EntityType, Guid? EntityId, string? IpHash, string? DetailsJson);
