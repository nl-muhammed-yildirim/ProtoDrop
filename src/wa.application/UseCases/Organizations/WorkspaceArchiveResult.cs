namespace wa.application.UseCases.Organizations;

/// <summary>Outcome of archiving a workspace.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="ReHomedMembers">Number of members moved back to General; 0 unless archived now.</param>
public sealed record WorkspaceArchiveResult(WorkspaceArchiveOutcome Outcome, int ReHomedMembers);
