using wa.domain.Collections;

namespace wa.application.UseCases.Collections;

/// <summary>What the store did for a status change: the status found under the row lock and the decision taken.</summary>
/// <param name="From">The status the entry had when the lock was taken.</param>
/// <param name="Decision">Whether the change was applied, a no-op or rejected.</param>
public sealed record EntryStatusChange(byte From, EntryStatusDecision Decision);
