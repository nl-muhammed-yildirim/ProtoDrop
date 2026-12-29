namespace wa.application.UseCases.Transfers;

/// <summary>US-043-04: one workspace an org admin can narrow My Files to.</summary>
/// <param name="Id">The workspace.</param>
/// <param name="Name">Workspace name.</param>
/// <param name="Archived">True when the workspace is archived.</param>
public sealed record MyFilesWorkspaceOption(Guid Id, string Name, bool Archived);
