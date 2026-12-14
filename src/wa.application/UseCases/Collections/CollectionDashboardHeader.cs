namespace wa.application.UseCases.Collections;

/// <summary>Collection summary shown above the owner's submissions list (US-027-01).</summary>
/// <param name="Id">Collection id.</param>
/// <param name="Title">Collection title.</param>
/// <param name="LinkId">8-char public link id, used to build the collect URL.</param>
/// <param name="Status">Stored <c>CollectionStatus</c> byte.</param>
/// <param name="CreatedAtUtc">UTC instant the collection was created: the "Opened" date of the dashboard strip (US-068-02).</param>
/// <param name="DueAtUtc">Optional UTC due date.</param>
/// <param name="ClosedAtUtc">UTC instant the collection was closed; null while it is not closed.</param>
public sealed record CollectionDashboardHeader(Guid Id, string Title, string LinkId, byte Status, DateTime CreatedAtUtc, DateTime? DueAtUtc, DateTime? ClosedAtUtc);
