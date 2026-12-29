namespace wa.application.UseCases.Organizations;

/// <summary>FR-043-5: what one workspace sent inside the reporting window (read-time aggregate, never stored).</summary>
/// <param name="Bytes">Total size of the transfers sent in the window.</param>
/// <param name="Count">Number of transfers sent in the window.</param>
public sealed record WorkspaceSentTotals(long Bytes, int Count);
