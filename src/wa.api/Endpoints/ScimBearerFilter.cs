using MediatR;
using Microsoft.Net.Http.Headers;
using wa.application.UseCases.Organizations;
using wa.domain.Errors;

namespace wa.api.Endpoints;

/// <summary>
/// US-039-03 (FR-039-2, EC-039-3): endpoint filter that checks the SCIM bearer secret against the organization named by the route value
/// <c>orgSlug</c>. Success stores the organization id under <see cref="OrgIdKey"/> and calls the next filter; every failure gives the same
/// 401 SCIM error. SCIM routes (#506) attach it with <c>AddEndpointFilter&lt;ScimBearerFilter&gt;()</c>.
/// </summary>
public sealed class ScimBearerFilter : IEndpointFilter
{
    /// <summary>The <c>HttpContext.Items</c> key that holds the authenticated organization id (a <see cref="Guid"/>).</summary>
    public const string OrgIdKey = "wa.scim.orgId";

    private const string Detail = ProblemCodes.ScimUnauthorized + ": The SCIM secret is missing, revoked or expired. Rotate your SCIM secret in organization settings.";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var slug = http.Request.RouteValues["orgSlug"]?.ToString() ?? string.Empty;
        var sender = http.RequestServices.GetRequiredService<ISender>();
        var orgId = await sender.Send(new AuthenticateScimCommand(slug, http.Request.Headers.Authorization.ToString()), http.RequestAborted);
        if (orgId is null)
        {
            http.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
            await ScimErrorWriter.WriteAsync(http.Response, StatusCodes.Status401Unauthorized, Detail, http.RequestAborted);
            return Results.Empty;
        }

        http.Items[OrgIdKey] = orgId.Value;
        return await next(context);
    }
}
