using MediatR;
using wa.api.Middleware;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Sso;
using wa.domain.Errors;

namespace wa.api.Endpoints;

/// <summary>US-038-01/02 (F-ENT-001): the OIDC routes of the Entra sign-in — start (TA-4.2 #43) and callback (#44). <c>mode=test</c> is the admin test; an absent mode is the member sign-in (US-038-02).</summary>
internal static class SsoEndpoints
{
    /// <summary>Maps the SSO routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapSsoEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TA-4.2 #43 (FR-038-1, FR-038-2): GET /api/v1/auth/sso/oidc/{orgSlug}/start[?mode=test] — test mode needs a session + OrgAdmin; member mode (no mode) needs none. 302 to the IdP and sets the signed wa.sso.state cookie (D9).
        endpoints.MapGet("/api/v1/auth/sso/oidc/{orgSlug}/start", async (string orgSlug, string? mode, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            Guid? userId = ctx.Items[SessionMiddleware.SessionUserIdKey] is Guid id ? id : null;
            if (userId is null && string.Equals(mode, "test", StringComparison.Ordinal))
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            StartOidcResult result;
            try
            {
                result = await sender.Send(new StartOidcCommand(orgSlug, userId, mode), ct);
            }
            catch (OrgNotFoundException ex) { throw new BusinessException(ProblemCodes.NotFound, ex.Message, ex); }
            catch (OrganizationForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }

            if (result.CookieValue is not null)
                ctx.Response.Cookies.Append(SsoStateCookie.CookieName, result.CookieValue, StateCookieOptions(SsoStateCookie.Lifetime));
            return Results.Redirect(result.RedirectUrl);
        });

        // TA-4.2 #44 (FR-038-1, FR-038-2, EC-038-6): GET /api/v1/auth/sso/oidc/{orgSlug}/callback — a browser navigation: always deletes the state and link cookies and always answers with a 302; never Problem+JSON.
        // A member sign-in sets wa.session (same options as login); a link-required outcome sets the pending-link cookie (D-44) and no session.
        endpoints.MapGet("/api/v1/auth/sso/oidc/{orgSlug}/callback", async (string orgSlug, string? code, string? state, string? error, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            var cookieValue = ctx.Request.Cookies[SsoStateCookie.CookieName];
            ctx.Response.Cookies.Delete(SsoStateCookie.CookieName, StateCookieOptions(null));
            Guid? userId = ctx.Items[SessionMiddleware.SessionUserIdKey] is Guid id ? id : null;
            var result = await sender.Send(new CompleteOidcCommand(orgSlug, userId, cookieValue, code, state, error) { ClientIp = ctx.Connection.RemoteIpAddress?.ToString() }, ct);
            // A fresh link cookie replaces any older one; otherwise the old one is cleared (one Set-Cookie per name).
            if (result.LinkCookieValue is null) ctx.Response.Cookies.Delete(SsoLinkCookie.CookieName, LinkCookieOptions(null));
            if (result.SessionToken is not null)
                ctx.Response.Cookies.Append("wa.session", result.SessionToken, SessionCookieOptions());
            if (result.LinkCookieValue is not null)
                ctx.Response.Cookies.Append(SsoLinkCookie.CookieName, result.LinkCookieValue, LinkCookieOptions(SsoLinkCookie.Lifetime));
            return Results.Redirect(result.RedirectUrl);
        });

        return endpoints;
    }

    /// <summary>Cookie settings of the <c>wa.session</c> cookie, the same as login and magic-link redeem (TA-9.1).</summary>
    internal static CookieOptions SessionCookieOptions() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        MaxAge = TimeSpan.FromDays(wa.application.UseCases.Auth.SessionTokenService.LifetimeDays),
    };

    /// <summary>Cookie settings of the <c>wa.sso.link</c> cookie (D6): HttpOnly, Secure, SameSite=Lax, host-only, scoped to <c>/api/v1/auth/</c>.</summary>
    /// <param name="maxAge">Lifetime when setting the cookie; null when deleting it.</param>
    internal static CookieOptions LinkCookieOptions(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = SsoLinkCookie.CookiePath,
        MaxAge = maxAge,
    };

    /// <summary>Cookie settings of D9: HttpOnly, Secure, SameSite=Lax (the return from the IdP is a top-level GET), host-only, scoped to the SSO path.</summary>
    private static CookieOptions StateCookieOptions(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = SsoStateCookie.CookiePath,
        MaxAge = maxAge,
    };
}
