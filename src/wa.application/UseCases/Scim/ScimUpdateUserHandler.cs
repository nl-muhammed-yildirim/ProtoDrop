using MediatR;
using wa.application.Ports;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (FR-039-4): applies a PUT or PATCH and emits <c>scim.user_synced</c> only when a stored value changed (FR-039-8).</summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Event publisher.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class ScimUpdateUserHandler(IScimUserStore store, IEventPublisher events, TimeProvider timeProvider) : IRequestHandler<ScimUpdateUserCommand, ScimUserResource>
{
    private readonly IScimUserStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The resource does not exist, or the change is not valid.</exception>
    public async Task<ScimUserResource> Handle(ScimUpdateUserCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Func<ScimUserWrite, ScimUserWrite> apply;
        if (request.Replace is not null)
        {
            var replace = request.Replace;
            replace.EnsureValid();
            apply = _ => replace;
        }
        else
        {
            var ops = request.Ops ?? throw ScimRequestException.InvalidValue("The request holds no change.");
            apply = current => ScimPatchApplier.Apply(current, ops);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var result = await _store.UpdateAsync(new ScimUpdate(request.OrgId, request.OrgSlug, request.Id, apply, now), cancellationToken);
        var resource = result.Resource ?? throw ScimRequestException.NotFound();
        if (result.Changed && result.Action is not null)
            await ScimUserSyncedEmitter.EmitAsync(_events, now, request.OrgId, resource.Id, result.Action, cancellationToken);
        return resource;
    }
}
