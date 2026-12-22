using MediatR;

namespace wa.application.UseCases.Albums;

/// <summary>Creates an album for the signed-in owner (US-034-01, TA-4.2 #39).</summary>
/// <param name="OwnerAppUserId">The session user who owns the new album.</param>
/// <param name="Title">Raw title from the request body.</param>
/// <param name="Password">Optional plain password from the request body; hashed before storage, never logged.</param>
/// <param name="MaxSizeBytes">Optional size cap in bytes; null means the plan storage quota.</param>
public sealed record CreateAlbumCommand(Guid OwnerAppUserId, string? Title, string? Password, long? MaxSizeBytes) : IRequest<CreateAlbumResult>;
