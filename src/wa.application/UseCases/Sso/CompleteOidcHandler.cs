using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.Extensions.Configuration;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Scim;
using wa.domain;
using wa.domain.Scim;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Sso;

/// <summary>
/// US-038-01/02 (FR-038-1, FR-038-2, EC-038-1/2/4/5/6, D-44, D8): checks the state cookie, redeems the code and validates the id_token.
/// Test mode (admin) writes nothing and answers with the test result URL. Member mode resolves the account (D5): a linked subject signs in; an existing account with the same email
/// gets a pending-link cookie and no session (D-44); an unknown email is created only when the tenant verified the email domain (<c>xms_edov</c>) and the address is not a platform admin/operator.
/// Always answers with a redirect URL; every failure is a short outcome value, never a raw IdP error.
/// </summary>
/// <param name="configs">Finds the Entra configuration by slug.</param>
/// <param name="client">Redeems the code and validates the token.</param>
/// <param name="cookie">Verifies the state cookie.</param>
/// <param name="configuration">Source of <c>Wa:Url:Api</c>, <c>Wa:Url:Public</c>, <c>Wa:AdminEmails</c> and <c>Wa:OperatorEmails</c>.</param>
/// <param name="users">Finds an existing account by email.</param>
/// <param name="accounts">Finds a linked account and creates the JIT account.</param>
/// <param name="plans">Reads the default plan for a JIT account.</param>
/// <param name="linkCookie">Signs the pending-link cookie.</param>
/// <param name="minter">Mints the session token.</param>
/// <param name="events">Publishes <c>sso.login</c>, and <c>scim.user_synced</c> when an inactive SCIM resource ended a JIT membership.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class CompleteOidcHandler(
    IIdpConfigStore configs,
    IEntraOidcClient client,
    SsoStateCookie cookie,
    IConfiguration configuration,
    IAppUserStore users,
    ISsoAccountStore accounts,
    IPlansStore plans,
    SsoLinkCookie linkCookie,
    ISessionTokenMinter minter,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time)
    : IRequestHandler<CompleteOidcCommand, CompleteOidcResult>
{
    private const string MemberMode = "member";
    private const string UnknownSlug = "unknown";

    private readonly IIdpConfigStore _configs = configs;
    private readonly IEntraOidcClient _client = client;
    private readonly SsoStateCookie _cookie = cookie;
    private readonly IConfiguration _configuration = configuration;
    private readonly IAppUserStore _users = users;
    private readonly ISsoAccountStore _accounts = accounts;
    private readonly IPlansStore _plans = plans;
    private readonly SsoLinkCookie _linkCookie = linkCookie;
    private readonly ISessionTokenMinter _minter = minter;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    public async Task<CompleteOidcResult> Handle(CompleteOidcCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var publicBase = SsoConfigUrls.Public(_configuration);

        if (!_cookie.TryRead(request.CookieValue, out var payload))
        {
            // Without a readable state the mode is unknown: a signed-in caller gets the test page (T-038-01 behaviour), a guest the member page (D2).
            if (request.UserId is not null) return new CompleteOidcResult(SsoUrls.ResultUri(publicBase, SsoTestOutcome.StateMismatch), null, null);
            return Fail(publicBase, request.Slug, UnknownSlug, SsoMemberOutcome.StateMismatch);
        }

        if (string.Equals(payload.Mode, MemberMode, StringComparison.Ordinal))
            return await EvaluateMemberAsync(request, payload, publicBase, cancellationToken);

        var outcome = await EvaluateTestAsync(request, payload, cancellationToken);
        return new CompleteOidcResult(SsoUrls.ResultUri(publicBase, outcome), null, null);
    }

    private async Task<SsoTestOutcome> EvaluateTestAsync(CompleteOidcCommand request, SsoStatePayload payload, CancellationToken ct)
    {
        if (!string.Equals(payload.Mode, "test", StringComparison.Ordinal)) return SsoTestOutcome.StateMismatch;
        if (!SameText(payload.State, request.State)) return SsoTestOutcome.StateMismatch;
        if (!string.Equals(payload.Slug, request.Slug, StringComparison.Ordinal)) return SsoTestOutcome.StateMismatch;
        if (request.UserId is null || request.UserId.Value != payload.Uid) return SsoTestOutcome.StateMismatch;
        if (!string.IsNullOrEmpty(request.Error) || string.IsNullOrEmpty(request.Code)) return SsoTestOutcome.BadToken;

        var config = await _configs.FindOidcBySlugAsync(request.Slug, ct);
        if (config is null || config.OrgId != payload.OrgId) return SsoTestOutcome.StateMismatch;
        var redirectUri = SsoUrls.CallbackUri(SsoConfigUrls.Api(_configuration), config.Slug);
        return (await _client.RedeemAsync(config.TenantId, config.ClientId, request.Code, redirectUri, payload.Cv, payload.Nonce, ct)).Outcome;
    }

    private async Task<CompleteOidcResult> EvaluateMemberAsync(CompleteOidcCommand request, SsoStatePayload payload, string publicBase, CancellationToken ct)
    {
        var slug = payload.Slug;
        if (!SameText(payload.State, request.State) || !string.Equals(slug, request.Slug, StringComparison.Ordinal))
            return Fail(publicBase, slug, slug, SsoMemberOutcome.StateMismatch);
        if (!string.IsNullOrEmpty(request.Error) || string.IsNullOrEmpty(request.Code))
            return Fail(publicBase, slug, slug, SsoMemberOutcome.BadToken);

        var config = await _configs.FindOidcBySlugAsync(slug, ct);
        if (config is null || config.OrgId != payload.OrgId) return Fail(publicBase, slug, slug, SsoMemberOutcome.StateMismatch);

        var redirectUri = SsoUrls.CallbackUri(SsoConfigUrls.Api(_configuration), config.Slug);
        var redeem = await _client.RedeemAsync(config.TenantId, config.ClientId, request.Code, redirectUri, payload.Cv, payload.Nonce, ct);
        if (redeem.Outcome == SsoTestOutcome.Upstream) return Fail(publicBase, slug, slug, SsoMemberOutcome.Upstream);
        if (redeem.Outcome != SsoTestOutcome.Ok || redeem.Identity is not { } identity) return Fail(publicBase, slug, slug, SsoMemberOutcome.BadToken);

        // US-038-05 (FR-038-4): the required group is checked before any lookup, so a refused person gets no session, no link cookie and no account.
        if (SsoGroupEntitlement.Check(config.RequiredGroup, identity) is { } denial)
        {
            var ipHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp);
            await _configs.WriteSsoLoginDeniedAsync(config.OrgId, identity.Email, config.RequiredGroup!, SsoGroupEntitlement.AuditReason(denial), ipHash, ct);
            return Fail(publicBase, slug, slug, SsoMemberOutcome.NotInGroup);
        }

        var externalId = $"{config.OrgId:n}:{identity.Subject}";
        var now = _time.GetUtcNow().UtcDateTime;

        // D5 case 1/2: the link wins over the email; a deleted account is never signed in.
        var linked = await _accounts.FindByExternalIdAsync(externalId, ct);
        if (linked is not null)
        {
            if (linked.DeletedAtUtc is not null || linked.DeprovisionedAtUtc is not null) return Fail(publicBase, slug, slug, SsoMemberOutcome.NotEntitled);
            return await SignInAsync(publicBase, config, linked.Id, identity.TokenId, now, ct);
        }

        if (identity.Email is null) return Fail(publicBase, slug, slug, SsoMemberOutcome.NotEntitled);

        // D5 case 3/4: an account with this email exists. D-44: no link and no session until it proves itself.
        var existing = await _users.FindByEmailAsync(identity.Email, ct);
        if (existing is not null) return await LinkRequiredOrRefusedAsync(publicBase, config, existing, identity, externalId, now, ct);

        // D5 case 5 / D8: JIT only for a tenant-verified domain and never for a platform admin or operator address.
        if (!identity.EmailDomainVerified || IsPlatformAddress(identity.Email)) return Fail(publicBase, slug, slug, SsoMemberOutcome.NotEntitled);

        var plan = await _plans.GetAsync(Plan.DefaultCode, ct);
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = identity.Email,
            EmailConfirmed = true,
            DisplayName = DisplayNameOf(identity),
            PasswordHash = null,
            PlanId = plan.Id,
            Theme = "system",
            CreatedAtUtc = now,
            PrimaryOrgId = config.OrgId,
            ExternalId = externalId,
            ProvisioningSource = wa.domain.Scim.ProvisioningSource.SsoJit,
        };
        var jit = await _accounts.CreateJitAsync(user, config.OrgId, now, ct);
        if (!jit.Created)
        {
            // Lost a race on the email: the winner is an existing account now.
            var winner = await _users.FindByEmailAsync(identity.Email, ct);
            return winner is null ? Fail(publicBase, slug, slug, SsoMemberOutcome.NotEntitled) : await LinkRequiredOrRefusedAsync(publicBase, config, winner, identity, externalId, now, ct);
        }

        _telemetry.LogEvent(TelemetryEvents.UserCreated);
        if (jit.ScimDeactivatedId is { } scimId)
            await ScimUserSyncedEmitter.EmitAsync(_events, now, config.OrgId, scimId, ScimProtocol.ActionDeactivated, ct);
        return await SignInAsync(publicBase, config, user.Id, identity.TokenId, now, ct);
    }

    private async Task<CompleteOidcResult> SignInAsync(string publicBase, OidcLoginConfig config, Guid userId, string? jti, DateTime now, CancellationToken ct)
    {
        await SsoLoginEmitter.EmitAsync(_events, _telemetry, now, config.OrgId, config.Slug, userId, jti, ct);
        return new CompleteOidcResult(SsoUrls.SignInUri(publicBase, config.Slug, SsoMemberOutcome.SignedIn), _minter.Mint(userId), null);
    }

    private async Task<CompleteOidcResult> LinkRequiredOrRefusedAsync(string publicBase, OidcLoginConfig config, AppUser existing, OidcIdentity identity, string externalId, DateTime now, CancellationToken ct)
    {
        if (existing.DeletedAtUtc is not null || existing.DeprovisionedAtUtc is not null) return Fail(publicBase, config.Slug, config.Slug, SsoMemberOutcome.NotEntitled);
        if (existing.ExternalId is not null) return Fail(publicBase, config.Slug, config.Slug, SsoMemberOutcome.LinkConflict);

        // US-039-01 (D-51 A): an account this organization's SCIM created links on its first SSO sign-in when the tenant verified the domain.
        if (existing.ProvisioningSource == wa.domain.Scim.ProvisioningSource.Scim && existing.PrimaryOrgId == config.OrgId
            && identity.EmailDomainVerified && !IsPlatformAddress(existing.Email)
            && await _accounts.LinkScimProvisionedAsync(existing.Id, config.OrgId, externalId, now, ct))
            return await SignInAsync(publicBase, config, existing.Id, identity.TokenId, now, ct);

        var exp = _linkCookie.Time.GetUtcNow().Add(SsoLinkCookie.Lifetime).ToUnixTimeSeconds();
        var value = _linkCookie.Issue(new SsoLinkPayload(1, existing.Id, config.OrgId, config.Slug, externalId, exp));
        return new CompleteOidcResult(SsoUrls.SignInUri(publicBase, config.Slug, SsoMemberOutcome.LinkRequired), null, value);
    }

    private CompleteOidcResult Fail(string publicBase, string routeSlug, string telemetrySlug, SsoMemberOutcome outcome)
    {
        var reason = SsoMemberOutcomeWire.TelemetryReason(outcome);
        if (reason is not null) _telemetry.SsoLoginFailed(telemetrySlug, reason);
        return new CompleteOidcResult(SsoUrls.SignInUri(publicBase, routeSlug, outcome), null, null);
    }

    private bool IsPlatformAddress(string lowercasedEmail) =>
        InList("Wa:AdminEmails", lowercasedEmail) || InList("Wa:OperatorEmails", lowercasedEmail);

    private bool InList(string key, string lowercasedEmail) =>
        (_configuration[key] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(e => string.Equals(e, lowercasedEmail, StringComparison.OrdinalIgnoreCase));

    /// <summary>EC-038-4: <c>given_name + " " + family_name</c>, else the email local part; never blank.</summary>
    private static string DisplayNameOf(OidcIdentity identity)
    {
        var name = $"{identity.GivenName} {identity.FamilyName}".Trim();
        if (name.Length == 0) name = identity.Email![..identity.Email!.IndexOf('@', StringComparison.Ordinal)];
        return name.Length > 100 ? name[..100] : name;
    }

    private static bool SameText(string a, string? b) =>
        b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
