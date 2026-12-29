using MediatR;

namespace wa.application.UseCases.Transfers;

/// <summary>US-043-04 (FR-043-6, AC-043-3): resolves which workspace My Files is narrowed to for the session user.</summary>
/// <param name="UserId">The signed-in user.</param>
/// <param name="WorkspaceId">Workspace the caller asked for; null for no preference ("all").</param>
public sealed record GetMyFilesScopeQuery(Guid UserId, Guid? WorkspaceId) : IRequest<MyFilesScope>;
