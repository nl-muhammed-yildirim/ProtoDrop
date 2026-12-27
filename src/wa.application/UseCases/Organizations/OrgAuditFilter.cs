using System.Globalization;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>Parsed audit filter (FR-040-6, EC-040-3). Every member is optional; <see langword="null"/> means no restriction.</summary>
/// <param name="ActorId">Filter by actor user id.</param>
/// <param name="ActorEmail">Filter by effective actor email or system/SCIM name; lower-case. PII (TA-9.4).</param>
/// <param name="ActionPrefix">Prefix of the action name.</param>
/// <param name="EntityType">Exact entity type.</param>
/// <param name="FromUtc">Inclusive lower bound.</param>
/// <param name="ToUtcExclusive">Exclusive upper bound.</param>
/// <param name="FromLabel">The lower bound as the caller gave it (yyyy-MM-dd), for file names and details.</param>
/// <param name="ToLabel">The upper bound as the caller gave it (yyyy-MM-dd), for file names and details.</param>
public sealed record OrgAuditFilter(Guid? ActorId, string? ActorEmail, string? ActionPrefix, string? EntityType, DateTime? FromUtc, DateTime? ToUtcExclusive, string? FromLabel, string? ToLabel)
{
    private const string DateOnlyFormat = "yyyy-MM-dd";

    /// <summary>Parses the raw query values.</summary>
    /// <param name="actor">A user id, or an email / <c>system</c> / <c>scim:{slug}</c> name.</param>
    /// <param name="action">Action prefix.</param>
    /// <param name="entityType">Exact entity type.</param>
    /// <param name="from">A date (yyyy-MM-dd, whole UTC day) or an ISO 8601 instant.</param>
    /// <param name="to">A date (yyyy-MM-dd, whole UTC day) or an ISO 8601 instant (inclusive).</param>
    /// <returns>The filter.</returns>
    /// <exception cref="OrganizationValidationException">A value is too long or not parseable, or <paramref name="from"/> is not before <paramref name="to"/>.</exception>
    public static OrgAuditFilter Parse(string? actor, string? action, string? entityType, string? from, string? to)
    {
        Guid? actorId = null;
        string? actorEmail = null;
        actor = actor?.Trim();
        if (!string.IsNullOrEmpty(actor))
        {
            if (actor.Length > OrgAuditEntry.ActorEmailMaxLength) throw OrganizationValidationException.ForAuditFilter("actor");
            if (Guid.TryParse(actor, out var id)) actorId = id;
            else actorEmail = actor.ToLowerInvariant();
        }

        var actionPrefix = Normalize(action, OrgAuditEntry.ActionMaxLength, "action");
        var type = Normalize(entityType, OrgAuditEntry.EntityTypeMaxLength, "entityType");

        var (fromUtc, fromLabel) = ParseBound(from, "from", isTo: false);
        var (toUtc, toLabel) = ParseBound(to, "to", isTo: true);
        if (fromUtc is not null && toUtc is not null && fromUtc >= toUtc) throw OrganizationValidationException.ForAuditFilter("to");

        return new OrgAuditFilter(actorId, actorEmail, actionPrefix, type, fromUtc, toUtc, fromLabel, toLabel);
    }

    private static string? Normalize(string? value, int maxLength, string field)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Length > maxLength) throw OrganizationValidationException.ForAuditFilter(field);
        return value;
    }

    private static (DateTime? Utc, string? Label) ParseBound(string? raw, string field, bool isTo)
    {
        raw = raw?.Trim();
        if (string.IsNullOrEmpty(raw)) return (null, null);

        if (DateTime.TryParseExact(raw, DateOnlyFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day))
            return (isTo ? day.AddDays(1) : day, day.ToString(DateOnlyFormat, CultureInfo.InvariantCulture));

        if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var instant))
            throw OrganizationValidationException.ForAuditFilter(field);

        instant = DateTime.SpecifyKind(instant, DateTimeKind.Utc);
        return (isTo ? instant.AddTicks(1) : instant, instant.ToString(DateOnlyFormat, CultureInfo.InvariantCulture));
    }
}
