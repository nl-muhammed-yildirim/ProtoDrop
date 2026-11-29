namespace wa.application.UseCases.Collections;

/// <summary>One submission row in the owner's list (US-027-01).</summary>
/// <param name="Id">Entry id.</param>
/// <param name="SenderName">Contributor name; null for an anonymous submission.</param>
/// <param name="SenderEmail">Contributor email; null when not given.</param>
/// <param name="FileCount">Number of files in the entry.</param>
/// <param name="SizeBytes">Total size of the entry's files in bytes.</param>
/// <param name="Status">Stored <c>CollectionEntryStatus</c> byte.</param>
/// <param name="CreatedAtUtc">UTC submit time.</param>
public sealed record CollectionEntryRow(Guid Id, string? SenderName, string? SenderEmail, int FileCount, long SizeBytes, byte Status, DateTime CreatedAtUtc);
