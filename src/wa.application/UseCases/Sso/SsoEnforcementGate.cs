using wa.domain;

namespace wa.application.UseCases.Sso;

/// <summary>
/// US-038-04 (FR-038-5, AC-038-3): blocks local sign-in (password, signup of a known email, magic-link redeem) for members of an organization that requires SSO.
/// Call it only after the credential is proven, so the org slug is shown only to the credential holder. OrgAdmins are exempt (break-glass, owner decision 2026-12-31).
/// </summary>
/// <param name="lookup">Finds the enforcing organization of a user.</param>
/// <param name="linkCookie">Codec of the signed <c>wa.sso.link</c> cookie (D-44 first link).</param>
public sealed class SsoEnforcementGate(ISsoEnforcementLookup lookup, SsoLinkCookie linkCookie)
{
    private readonly ISsoEnforcementLookup _lookup = lookup;
    private readonly SsoLinkCookie _linkCookie = linkCookie;

    /// <summary>Throws when the user's organization requires SSO and no exemption applies.</summary>
    /// <param name="user">The account whose credential was proven.</param>
    /// <param name="linkCookieValue">Value of the <c>wa.sso.link</c> cookie; may be null.</param>
    /// <param name="emailProven">True when the request itself proves the mailbox (magic-link redeem).</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the sign-in is allowed.</returns>
    /// <exception cref="SsoEnforcedException">The organization requires SSO and the sign-in is not exempt.</exception>
    public async Task EnsureLocalSignInAllowedAsync(AppUser user, string? linkCookieValue, bool emailProven, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        var enf = await _lookup.FindAsync(user.Id, ct);
        if (enf is null) return;
        if (enf.Role == OrgMemberRole.OrgAdmin) return; // break-glass: an admin can always turn enforcement off
        // D-44 first link: a valid signed link cookie for this user and this org lets the existing local proof finish the link.
        if (_linkCookie.TryRead(linkCookieValue, out var p) && p.Uid == user.Id && p.OrgId == enf.OrgId
            && user.ExternalId is null && (user.EmailConfirmed || emailProven))
            return;
        throw new SsoEnforcedException(enf.Slug);
    }
}
