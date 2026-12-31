using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;

namespace wa.application.UseCases.Sso;

/// <summary>
/// D-44 (US-038-02): after a normal sign-in that carried the <c>wa.sso.link</c> cookie, links the external id to the account that just proved itself.
/// Checks the cookie, that the signed-in account is the one the cookie names, then writes the link. Emits <c>sso.login</c> only when a link was newly written.
/// </summary>
/// <param name="cookie">Verifies the link cookie.</param>
/// <param name="store">Writes the link.</param>
/// <param name="events">Publishes <c>sso.login</c>.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class CompleteSsoLinkHandler(SsoLinkCookie cookie, ISsoAccountStore store, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<CompleteSsoLinkCommand, string>
{
    private readonly SsoLinkCookie _cookie = cookie;
    private readonly ISsoAccountStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    public async Task<string> Handle(CompleteSsoLinkCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_cookie.TryRead(request.CookieValue, out var payload)) return "expired";
        if (payload.Uid != request.UserId) return "other_account";

        var now = _time.GetUtcNow().UtcDateTime;
        var outcome = await _store.LinkAsync(request.UserId, payload.OrgId, payload.Ext, now, cancellationToken);
        switch (outcome)
        {
            case SsoLinkOutcome.Linked:
                await SsoLoginEmitter.EmitAsync(_events, _telemetry, now, payload.OrgId, payload.Slug, request.UserId, null, cancellationToken);
                return "linked";
            case SsoLinkOutcome.AlreadyLinked: return "linked";
            case SsoLinkOutcome.Conflict: return "conflict";
            case SsoLinkOutcome.Unconfirmed: return "unconfirmed";
            default: return "expired";
        }
    }
}
