using MediatR;
using wa.application.Ports;
using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (FR-039-5, D-53): removes the resource and emits <c>scim.user_synced</c> with action <c>deleted</c>.</summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Event publisher.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class ScimDeleteUserHandler(IScimUserStore store, IEventPublisher events, TimeProvider timeProvider) : IRequestHandler<ScimDeleteUserCommand, Unit>
{
    private readonly IScimUserStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The resource does not exist in the organization (404 <c>noTarget</c>).</exception>
    public async Task<Unit> Handle(ScimDeleteUserCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!await _store.DeleteAsync(request.OrgId, request.OrgSlug, request.Id, now, cancellationToken)) throw ScimRequestException.NotFound();
        await ScimUserSyncedEmitter.EmitAsync(_events, now, request.OrgId, request.Id, ScimProtocol.ActionDeleted, cancellationToken);
        return Unit.Value;
    }
}
