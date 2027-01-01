using MediatR;
using wa.application.Ports;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (FR-039-3, D1): creates the resource and emits <c>scim.user_synced</c> once.</summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Event publisher.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class ScimCreateUserHandler(IScimUserStore store, IEventPublisher events, TimeProvider timeProvider) : IRequestHandler<ScimCreateUserCommand, ScimUserResource>
{
    private readonly IScimUserStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The attributes are not valid, or the userName is taken.</exception>
    public async Task<ScimUserResource> Handle(ScimCreateUserCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Write.EnsureValid();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var result = await _store.CreateAsync(new ScimCreate(request.OrgId, request.OrgSlug, request.Write, now), cancellationToken);
        await ScimUserSyncedEmitter.EmitAsync(_events, now, request.OrgId, result.Resource.Id, result.Action, cancellationToken);
        return result.Resource;
    }
}
