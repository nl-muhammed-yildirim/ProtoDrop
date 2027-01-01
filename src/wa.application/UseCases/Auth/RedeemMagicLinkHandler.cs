using System.Security.Cryptography;
using MediatR;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Sso;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Auth;

/// <summary>
/// T-008-04 (FR-008-1 / FR-008-3): redeem a magic-link token — verify single-use + expiry, sign in, mint session token.
/// Unknown email → create AppUser on redeem (sign-up is sign-in); user_created emitted BEFORE login_success.
/// Existing unconfirmed account → confirmed and its unverified password wiped; soft-deleted account → LinkExpiredException.
/// Expired/redeemed/unknown → LinkExpiredException (410 Gone at endpoint).
/// </summary>
/// <param name="tokens">Store that looks up and redeems the token row.</param>
/// <param name="users">Store used to find or create the account.</param>
/// <param name="plans">Store used to resolve the default plan and the plan code.</param>
/// <param name="telemetry">Reporter for the <c>user_created</c> and <c>login_success</c> events.</param>
/// <param name="minter">Mints the session token returned to the caller.</param>
/// <param name="timeProvider">Clock source; <see cref="TimeProvider.System"/> in production.</param>
/// <param name="gate">US-038-04: blocks local sign-in for members of an organization that requires SSO.</param>
public sealed class RedeemMagicLinkHandler(
    IAuthTokenStore tokens,
    IAppUserStore users,
    IPlansStore plans,
    WaTelemetryReporter telemetry,
    ISessionTokenMinter minter,
    TimeProvider timeProvider,
    SsoEnforcementGate gate) : IRequestHandler<RedeemMagicLinkCommand, RedeemMagicLinkResult>
{
    /// <summary>Lifetime of a magic link in seconds (10 minutes, frozen in Open-Decisions-and-Constants Part 2 and TA-9.1).</summary>
    public const int TtlSeconds = 600;

    private readonly IAuthTokenStore _tokens = tokens;
    private readonly IAppUserStore _users = users;
    private readonly IPlansStore _plans = plans;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly ISessionTokenMinter _minter = minter;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly SsoEnforcementGate _gate = gate;

    /// <inheritdoc />
    public async Task<RedeemMagicLinkResult> Handle(RedeemMagicLinkCommand request, CancellationToken cancellationToken)
    {
        // 1. Validate token is non-empty and base64-decodable (TA-4.2a: malformed ≠ unknown hash — VALIDATION at endpoint).
        if (string.IsNullOrWhiteSpace(request.Token))
            throw RedeemValidationException.ForMissingToken();

        try { _ = Convert.FromBase64String(request.Token); } // our tokens are always base64 — reject malformed early (400, not 410)
        catch (FormatException) { throw RedeemValidationException.ForInvalidToken(); }

        // 2. Compute SHA-256 hex of the raw token and look up the AuthToken row.
        var tokenHashHex = ComputeSha256Hex(request.Token);
        var authToken = await _tokens.FindByHashAsync(tokenHashHex, cancellationToken);

        // 3. EC-008-3: null (unknown hash), an org invite token (US-040-02: not a sign-in link), expired, OR already redeemed → same LinkExpiredException (don't leak which).
        if (authToken is null || authToken.Purpose == AuthToken.OrgInvitePurpose || authToken.RedeemedAtUtc is not null || _timeProvider.GetUtcNow().UtcDateTime > authToken.ExpiresAtUtc)
            throw LinkExpiredException.ForLinkExpired();

        // 4. Mark the token redeemed (single-use, first redeem wins — AC-008-2).
        await _tokens.MarkRedeemedAsync(authToken.Id, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

        // 5. Look up the user by email (already lowercased + stored in AuthToken row).
        var email = authToken.Email;
        var existingUser = await _users.FindByEmailAsync(email, cancellationToken);

        AppUser? user;
        if (existingUser is null)
        {
            // FR-008-3: sign-up is sign-in — create the AppUser on redeem.
            var freePlan = await _plans.GetAsync(Plan.DefaultCode, cancellationToken);
            user = new AppUser
            {
                Id = Guid.NewGuid(),
                Email = email,
                EmailConfirmed = true, // magic link IS the confirmation (T-008-04)
                DisplayName = DeriveDisplayName(email),
                PasswordHash = null,
                PlanId = freePlan.Id,
                Theme = "system",
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
            };
            await _users.CreateAsync(user, cancellationToken);
            _telemetry.LogEvent(TelemetryEvents.UserCreated); // user_created emitted BEFORE login_success (plan D-2)
        }
        else
        {
            // CHORE-staging-blockers / US-039-01: a soft-deleted or SCIM-deprovisioned account is never signed in — same shape as an expired link (no-leak), like login/signup.
            if (existingUser.DeletedAtUtc is not null || existingUser.DeprovisionedAtUtc is not null)
                throw LinkExpiredException.ForLinkExpired();

            // US-038-04 (FR-038-5): redeem proves the mailbox, so the D-44 first link stays possible. Before the confirm step: a blocked member leaves no side effect but the burned token.
            try { await _gate.EnsureLocalSignInAllowedAsync(existingUser, request.SsoLinkCookieValue, true, cancellationToken); }
            catch (SsoEnforcedException)
            {
                _telemetry.LogEvent(TelemetryEvents.LoginFailed);
                throw;
            }

            // CHORE-staging-blockers: redeeming proves ownership of the email. An account that was never confirmed may have been pre-registered
            // by someone else with a password they chose, so confirm it and discard that unverified password (the owner sets a new one via forgot-password).
            if (!existingUser.EmailConfirmed)
            {
                // One transaction: confirm + wipe the password + move the session epoch (kills sessions minted at the pre-registration) + end SCIM ownership (D-55). False = deleted or deprovisioned in between, so no session.
                if (!await _users.ConfirmEmailAndClearPasswordAsync(existingUser.Id, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
                    throw LinkExpiredException.ForLinkExpired();
                existingUser.EmailConfirmed = true;
                existingUser.PasswordHash = null;
            }

            user = existingUser;
        }

        // 6. Resolve plan code from user's PlanId.
        var plan = await _plans.GetByIdAsync(user.PlanId, cancellationToken);
        if (plan is null)
            throw LinkExpiredException.ForLinkExpired(); // plan row missing → same shape as expired (no-leak)

        // 7. Mint session token + emit login_success telemetry.
        _telemetry.LogEvent(TelemetryEvents.LoginSuccess); // login_success emitted exactly once on success (D-4)

        return new RedeemMagicLinkResult(
            user.Id,
            user.Email,
            user.DisplayName,
            user.Theme,
            plan.Code,
            _minter.Mint(user.Id));
    }

    /// <summary>Compute SHA-256 hex (64 chars) of the raw token string — same algorithm as RequestMagicLinkHandler (TA-9.1).</summary>
    private static string ComputeSha256Hex(string token)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>FR-008-4: DisplayName defaults from the email local part — nothing else to derive it from.</summary>
    private static string DeriveDisplayName(string lowercasedEmail) => lowercasedEmail.Split('@')[0];
}
