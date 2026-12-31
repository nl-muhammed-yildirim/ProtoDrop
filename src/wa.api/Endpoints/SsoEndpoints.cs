using MediatR;
using wa.api.Middleware;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Sso;
using wa.domain.Errors;

namespace wa.api.Endpoints;

/// <summary>US-038-01 (F-ENT-001): the OIDC routes of the Entra test sign-in — start (TA-4.2 #43) and callback (#44). Only <c>mode=test</c> is built; the member modes come with US-038-02.</summary>
internal static class SsoEndpoints
{
    /// <summary>Maps the SSO routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapSsoEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TA-4.2 #43 (FR-038-1): GET /api/v1/auth/sso/oidc/{orgSlug}/start?mode=test — session + OrgAdmin; 302 to the IdP and sets the signed wa.sso.state cookie (D9).
        endpoints.MapGet("/api/v1/auth/sso/oidc/{orgSlug}/start", async (string orgSlug, string? mode, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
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

        // TA-4.2 #44 (FR-038-1, EC-038-6): GET /api/v1/auth/sso/oidc/{orgSlug}/callback — a browser navigation: always deletes the state cookie and always answers with a 302 to the result page; never Problem+JSON.
        endpoints.MapGet("/api/v1/auth/sso/oidc/{orgSlug}/callback", async (string orgSlug, string? code, string? state, string? error, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            var cookieValue = ctx.Request.Cookies[SsoStateCookie.CookieName];
            ctx.Response.Cookies.Delete(SsoStateCookie.CookieName, StateCookieOptions(null));
            Guid? userId = ctx.Items[SessionMiddleware.SessionUserIdKey] is Guid id ? id : null;
            var url = await sender.Send(new CompleteOidcCommand(orgSlug, userId, cookieValue, code, state, error), ct);
            return Results.Redirect(url);
        });

        return endpoints;
    }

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
