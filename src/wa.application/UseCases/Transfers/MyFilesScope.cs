namespace wa.application.UseCases.Transfers;

/// <summary>US-043-04: the workspace narrowing of My Files and, for an org admin, the choices to switch between.</summary>
/// <param name="FilterWorkspaceId">Workspace the list is narrowed to; null for no workspace predicate.</param>
/// <param name="Options">Workspaces an org admin can pick from; null for everyone else (no filter shown).</param>
public sealed record MyFilesScope(Guid? FilterWorkspaceId, IReadOnlyList<MyFilesWorkspaceOption>? Options);
