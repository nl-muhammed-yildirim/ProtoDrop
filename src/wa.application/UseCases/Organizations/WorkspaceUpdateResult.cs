namespace wa.application.UseCases.Organizations;

/// <summary>US-043-02: result of a workspace update.</summary>
/// <param name="Outcome">How the update ended.</param>
/// <param name="Name">Workspace name; set for <see cref="WorkspaceUpdateOutcome.Updated"/> and <see cref="WorkspaceUpdateOutcome.Unchanged"/>.</param>
/// <param name="PlanCode">Plan code; set for updated and unchanged.</param>
/// <param name="Status">Stored workspace status; set for updated and unchanged.</param>
/// <param name="LimitsOverrides">Present override values by wire key; set for updated and unchanged.</param>
/// <param name="ExistingName">The colliding name for <see cref="WorkspaceUpdateOutcome.NameTaken"/>.</param>
public sealed record WorkspaceUpdateResult(
    WorkspaceUpdateOutcome Outcome,
    string? Name = null,
    string? PlanCode = null,
    byte Status = 0,
    IReadOnlyDictionary<string, long>? LimitsOverrides = null,
    string? ExistingName = null);
