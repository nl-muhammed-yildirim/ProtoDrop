using MediatR;
using wa.application.Ports;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-02: removes the group and emits <c>scim.group_synced</c>.</summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Event publisher.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class ScimDeleteGroupHandler(IScimGroupStore store, IEventPublisher events, TimeProvider timeProvider) : IRequestHandler<ScimDeleteGroupCommand, Unit>
{
    private readonly IScimGroupStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The group does not exist in the organization (404 <c>noTarget</c>).</exception>
    public async Task<Unit> Handle(ScimDeleteGroupCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!await _store.DeleteAsync(request.OrgId, request.OrgSlug, request.Id, now, cancellationToken)) throw ScimRequestException.NotFound();
        await ScimGroupSyncedEmitter.EmitAsync(_events, now, request.OrgId, request.Id, cancellationToken);
        return Unit.Value;
    }
}
