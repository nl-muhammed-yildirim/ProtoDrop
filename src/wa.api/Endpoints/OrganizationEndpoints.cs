using MediatR;
using wa.api.Middleware;
using wa.application.UseCases.Organizations;
using wa.domain.Errors;

namespace wa.api.Endpoints;

/// <summary>US-040-01 (F-ENT-003): the organization routes — create (TA-4.2 #50, session user, Business plan).</summary>
internal static class OrganizationEndpoints
{
    /// <summary>Maps the organization routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TA-4.2 #50 (FR-040-1): POST /api/v1/orgs — idempotent (TA-4.1.5); the plan gate (403) runs before field validation (400); a taken slug is 409 ORG_SLUG_TAKEN with suggestions as errors[].
        endpoints.MapPost("/api/v1/orgs", async (CreateOrganizationRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            try
            {
                var r = await sender.Send(new CreateOrganizationCommand(userId, req?.Name, req?.Slug, req?.Region, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new
                {
                    id = r.Id.ToString("n"),
                    slug = r.Slug,
                    name = r.Name,
                    region = r.Region,
                    plan = r.PlanCode,
                    role = r.Role,
                    generalWorkspaceId = r.GeneralWorkspaceId.ToString("n"),
                    createdAt = EndpointFormatting.AsUtc(r.CreatedAtUtc)
                }, statusCode: 201);
            }
            catch (OrganizationForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }
            catch (OrganizationValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }
            catch (OrgSlugTakenException ex)
            {
                throw new BusinessException(ProblemCodes.OrgSlugTaken, ex.Message, ex) { Errors = ex.Suggestions.Select(s => new ProblemFieldError("slug", s)).ToList() };
            }
            catch (OrganizationUserMissingException ex) { throw new BusinessException(ProblemCodes.Unauthenticated, ex.Message, ex); }
        });

        return endpoints;
    }
}
