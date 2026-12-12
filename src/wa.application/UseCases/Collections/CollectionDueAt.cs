using System.Globalization;

namespace wa.application.UseCases.Collections;

/// <summary>Shared parsing of the optional <c>dueAt</c> field of create (US-025-04) and re-open (US-028-03).</summary>
internal static class CollectionDueAt
{
    /// <summary>Parses the optional ISO-8601 due instant; an offset-less value is read as UTC (D-24: the SPA always sends an instant).</summary>
    /// <param name="raw">The raw <c>dueAt</c> from the request; null means no due date.</param>
    /// <returns>The UTC due instant, or null when none was given.</returns>
    /// <exception cref="CollectionValidationException">The value is not a parseable date-time.</exception>
    internal static DateTime? Parse(string? raw)
    {
        if (raw is null) return null;
        if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            throw CollectionValidationException.ForDueAtInvalid();
        return parsed.UtcDateTime;
    }
}
