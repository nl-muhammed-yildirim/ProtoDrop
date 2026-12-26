using MediatR;
using wa.api.Middleware;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Organizations;
using wa.domain.Errors;

namespace wa.api.Endpoints;

/// <summary>US-040-01 / US-040-02 (F-ENT-003): the organization routes — create (TA-4.2 #50, session user, Business plan), invite (#53), change role (#54), remove (#55) and accept an invite.</summary>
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

        // TA-4.2 #53 (FR-040-2): POST /api/v1/orgs/{orgId}/members/invite — OrgAdmin only; one single-use invite per address, valid ORG_INVITE_DAYS (D-42).
        endpoints.MapPost("/api/v1/orgs/{orgId:guid}/members/invite", (Guid orgId, InviteOrgMembersRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new InviteOrgMemberCommand(orgId, userId, req?.Emails, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new
                {
                    invites = r.Invites.Select(i => new { inviteId = i.InviteId.ToString("n"), email = i.Email, expiresAt = EndpointFormatting.AsUtc(i.ExpiresAtUtc) }),
                    alreadyMembers = r.AlreadyMembers
                });
            }));

        // TA-4.2 #54 (FR-040-3): PATCH /api/v1/orgs/{orgId}/members/{userId} — OrgAdmin only; the last OrgAdmin cannot be demoted (EC-040-2).
        endpoints.MapPatch("/api/v1/orgs/{orgId:guid}/members/{userId:guid}", (Guid orgId, Guid userId, UpdateOrgMemberRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async actorId =>
            {
                var r = await sender.Send(new UpdateOrgMemberCommand(orgId, actorId, userId, req?.Role, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new { userId = r.UserId.ToString("n"), role = r.Role });
            }));

        // TA-4.2 #55 (FR-040-3): DELETE /api/v1/orgs/{orgId}/members/{userId} — OrgAdmin only; sets LeftAtUtc, cancels the member's open invites, re-homes their organization transfers.
        endpoints.MapDelete("/api/v1/orgs/{orgId:guid}/members/{userId:guid}", (Guid orgId, Guid userId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async actorId =>
            {
                var r = await sender.Send(new RemoveOrgMemberCommand(orgId, actorId, userId, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new { userId = r.UserId.ToString("n"), reHomedTransfers = r.ReHomedTransfers });
            }));

        // US-040-02 (FR-040-3, AC-040-2): POST /api/v1/orgs/invites/accept — the signed-in invitee redeems the emailed single-use token and becomes a Member.
        endpoints.MapPost("/api/v1/orgs/invites/accept", (AcceptOrgInviteRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new AcceptOrgInviteCommand(userId, req?.Token), ct);
                return Results.Json(new { orgId = r.OrgId.ToString("n"), role = r.Role });
            }));

        return endpoints;
    }

    /// <summary>The shared 401 guard and exception mapping of the member routes.</summary>
    private static async Task<IResult> RunAsync(HttpContext ctx, Func<Guid, Task<IResult>> action)
    {
        if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
            return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
        try
        {
            return await action(userId);
        }
        catch (OrgNotFoundException ex) { throw new BusinessException(ProblemCodes.NotFound, ex.Message, ex); }
        catch (OrganizationForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }
        catch (OrganizationValidationException ex)
        {
            throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
        }
        catch (OrgSelfInviteException ex) { throw new BusinessException(ProblemCodes.SelfInvite, ex.Message, ex); }
        catch (OrgInviteRedeemedException ex) { throw new BusinessException(ProblemCodes.InviteRedeemed, ex.Message, ex); }
        catch (OrgLastAdminException ex) { throw new BusinessException(ProblemCodes.OrgLastAdmin, ex.Message, ex); }
        catch (LinkExpiredException ex) { throw new BusinessException(ProblemCodes.LinkExpired, ex.Message, ex); }
        catch (OrganizationUserMissingException ex) { throw new BusinessException(ProblemCodes.Unauthenticated, ex.Message, ex); }
    }
}

/// <summary>HTTP body of <c>POST /api/v1/orgs/{orgId}/members/invite</c>.</summary>
/// <param name="Emails">Addresses separated by comma, semicolon, whitespace or newline.</param>
internal sealed record InviteOrgMembersRequest(string? Emails);

/// <summary>HTTP body of <c>PATCH /api/v1/orgs/{orgId}/members/{userId}</c>.</summary>
/// <param name="Role"><c>member</c> or <c>orgAdmin</c>.</param>
internal sealed record UpdateOrgMemberRequest(string? Role);

/// <summary>HTTP body of <c>POST /api/v1/orgs/invites/accept</c>.</summary>
/// <param name="Token">The raw token from the invite email.</param>
internal sealed record AcceptOrgInviteRequest(string? Token);
