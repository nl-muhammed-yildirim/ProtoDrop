namespace wa.application.Ports;

/// <summary>US-040-04: plan codes of a workspace and of its organization, plus whether the workspace is active.</summary>
/// <param name="WorkspacePlanCode">Code of the plan the workspace row points at.</param>
/// <param name="OrgPlanCode">Code of the plan the owning organization points at.</param>
/// <param name="WorkspaceActive">True when the workspace status is active (false = archived).</param>
/// <param name="LimitsOverrides">US-043-02: the workspace's stored partial-limits JSON, or null when it has none.</param>
public sealed record WorkspacePlanCodes(string WorkspacePlanCode, string OrgPlanCode, bool WorkspaceActive, string? LimitsOverrides = null);
