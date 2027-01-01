using System.Globalization;
using MediatR;
using wa.api.Middleware;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Organizations;
using wa.domain;
using wa.domain.Errors;
using wa.domain.Transfers;

namespace wa.api.Endpoints;

/// <summary>US-040-01 / US-040-02 (F-ENT-003): the organization routes — create (TA-4.2 #50, session user, Business plan), list my organizations (#51), rename (#58), list members and open invites (#52), invite (#53), change role (#54), remove (#55), accept an invite, and the audit log: query (#56) and CSV export (#57); and the workspace routes (US-043-01): create (#67) and list (#68); edit (#69, US-043-02), archive (#70) and member assignment (#71, US-043-03).</summary>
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

        // TA-4.2 #51 (FR-040-1): GET /api/v1/orgs — the organizations where the session user is an active member, the primary organization first.
        endpoints.MapGet("/api/v1/orgs", (HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var items = await sender.Send(new ListMyOrgsQuery(userId), ct);
                return Results.Json(new
                {
                    items = items.Select(o => new { id = o.Id.ToString("n"), slug = o.Slug, name = o.Name, region = o.Region, plan = o.PlanCode, role = OrgMemberRole.WireName(o.Role) })
                });
            }));

        // TA-4.2 #58 (FR-040-1/5, FR-041-3): PATCH /api/v1/orgs/{orgId} — OrgAdmin only; renames with the #50 name rule; a region field is 409 RESIDENCY_IMMUTABLE and nothing changes; the org.updated audit row is written in the same transaction.
        endpoints.MapPatch("/api/v1/orgs/{orgId:guid}", (Guid orgId, UpdateOrganizationRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new UpdateOrganizationCommand(orgId, userId, req?.Name, req?.HasRegion() == true, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new { id = r.Id.ToString("n"), slug = r.Slug, name = r.Name, region = r.Region, plan = r.PlanCode, role = OrgMemberRole.WireName(r.Role) });
            }));

        // TA-4.2 #52 (FR-040-2/3): GET /api/v1/orgs/{orgId}/members — OrgAdmin only; active and left members plus the open invites.
        endpoints.MapGet("/api/v1/orgs/{orgId:guid}/members", (Guid orgId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var items = await sender.Send(new ListOrgMembersQuery(orgId, userId), ct);
                return Results.Json(new
                {
                    items = items.Select(i => new
                    {
                        userId = i.UserId?.ToString("n"),
                        inviteId = i.InviteId?.ToString("n"),
                        name = i.Name,
                        email = i.Email,
                        role = i.Role is { } r ? OrgMemberRole.WireName(r) : null,
                        status = i.Status,
                        joinedAt = i.JoinedAtUtc is { } j ? EndpointFormatting.AsUtc(j) : (DateTime?)null,
                        leftAt = i.LeftAtUtc is { } l ? EndpointFormatting.AsUtc(l) : (DateTime?)null,
                        expiresAt = i.ExpiresAtUtc is { } e ? EndpointFormatting.AsUtc(e) : (DateTime?)null,
                        workspaceId = i.WorkspaceId?.ToString("n"),
                        provisioned = i.Provisioned
                    })
                });
            }));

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

        // US-040-03 (FR-040-6, TA-4.2 #56): GET /api/v1/orgs/{orgId}/audit — OrgAdmin only; newest first, cursor paging (TA-4.1.4), filters actor/action/entityType/from/to.
        endpoints.MapGet("/api/v1/orgs/{orgId:guid}/audit", (Guid orgId, HttpRequest request, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var pageSize = OrgAuditEntry.PageSize;
                var limitParam = request.Query["limit"].FirstOrDefault() ?? pageSize.ToString(CultureInfo.InvariantCulture);
                if (!int.TryParse(limitParam, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) || limit <= 0 || limit > pageSize)
                    throw new BusinessException(ProblemCodes.Validation, $"limit must be a positive integer at most {pageSize}.");
                var r = await sender.Send(new QueryOrgAuditQuery(orgId, userId, request.Query["actor"].FirstOrDefault(), request.Query["action"].FirstOrDefault(),
                    request.Query["entityType"].FirstOrDefault(), request.Query["from"].FirstOrDefault(), request.Query["to"].FirstOrDefault(),
                    request.Query["cursor"].FirstOrDefault(), limit), ct);
                return Results.Json(new
                {
                    items = r.Items.Select(i => new
                    {
                        id = i.Id,
                        atUtc = EndpointFormatting.AsUtc(i.AtUtc),
                        actorId = i.ActorId?.ToString("n"),
                        actorName = i.ActorName,
                        actorEmail = i.ActorEmail,
                        action = i.Action,
                        entityType = i.EntityType,
                        entityId = i.EntityId?.ToString("n"),
                        ipHash = i.IpHash,
                        details = i.DetailsJson
                    }),
                    nextCursor = r.NextCursor
                });
            }));

        // US-040-03 (FR-040-7, TA-4.2 #57): GET /api/v1/orgs/{orgId}/audit/export.csv — OrgAdmin only; the same filters; at most ExportMaxRows rows (else 406); itself audited as org.audit_exported.
        endpoints.MapGet("/api/v1/orgs/{orgId:guid}/audit/export.csv", (Guid orgId, HttpRequest request, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new ExportOrgAuditQuery(orgId, userId, request.Query["actor"].FirstOrDefault(), request.Query["action"].FirstOrDefault(),
                    request.Query["entityType"].FirstOrDefault(), request.Query["from"].FirstOrDefault(), request.Query["to"].FirstOrDefault(),
                    ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Stream(stream => OrgAuditCsv.WriteAsync(stream, r.Stream, ctx.RequestAborted), "text/csv; charset=utf-8", r.FileName);
            }));

        // US-043-01 (FR-043-1, TA-4.2 #67): POST /api/v1/orgs/{orgId}/workspaces — OrgAdmin only; runs on the organization's plan; a taken name is 409 WORKSPACE_NAME_TAKEN with the existing name in errors[].
        endpoints.MapPost("/api/v1/orgs/{orgId:guid}/workspaces", (Guid orgId, CreateWorkspaceRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new CreateWorkspaceCommand(orgId, userId, req?.Name, req?.Description, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(WorkspaceBody(r), statusCode: 201);
            }));

        // US-043-01 (FR-043-5, TA-4.2 #68): GET /api/v1/orgs/{orgId}/workspaces — OrgAdmin only; General first, then by name.
        endpoints.MapGet("/api/v1/orgs/{orgId:guid}/workspaces", (Guid orgId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var items = await sender.Send(new ListWorkspacesQuery(orgId, userId), ct);
                return Results.Json(new { items = items.Select(WorkspaceBody) });
            }));

        // US-043-02 (FR-043-1, TA-4.2 #69): PATCH /api/v1/orgs/{orgId}/workspaces/{wsId} — OrgAdmin only; name, plan and limit overrides; General keeps its name (EC-043-6).
        endpoints.MapPatch("/api/v1/orgs/{orgId:guid}/workspaces/{wsId:guid}", (Guid orgId, Guid wsId, UpdateWorkspaceRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new UpdateWorkspaceCommand(orgId, userId, wsId, req?.Name, req?.Plan, req?.LimitsOverridesJson(), ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new
                {
                    id = wsId.ToString("n"),
                    name = r.Name,
                    plan = r.PlanCode,
                    status = r.Status == Workspace.ActiveStatus ? "active" : "archived",
                    limitsOverrides = r.LimitsOverrides ?? new Dictionary<string, long>()
                });
            }));

        // US-043-03 (FR-043-7, TA-4.2 #70): POST .../workspaces/{wsId}/archive — OrgAdmin only; sends stop, members return to General, transfers keep working.
        endpoints.MapPost("/api/v1/orgs/{orgId:guid}/workspaces/{wsId:guid}/archive", (Guid orgId, Guid wsId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new ArchiveWorkspaceCommand(orgId, userId, wsId, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new { id = wsId.ToString("n"), status = "archived", reHomedMembers = r.ReHomedMembers });
            }));

        // US-043-03 (FR-043-2, TA-4.2 #71): PATCH .../workspaces/{wsId}/members/{userId} — OrgAdmin only; moves one member into the workspace (General stores null).
        endpoints.MapPatch("/api/v1/orgs/{orgId:guid}/workspaces/{wsId:guid}/members/{userId:guid}", (Guid orgId, Guid wsId, Guid userId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async actorId =>
            {
                var r = await sender.Send(new AssignWorkspaceMemberCommand(orgId, actorId, wsId, userId, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new { userId = userId.ToString("n"), workspaceId = wsId.ToString("n"), workspaceName = r.WorkspaceName });
            }));

        // US-038-01 (FR-038-1, TA-4.2 #73): GET /api/v1/orgs/{orgId}/idp — OrgAdmin only; the configured providers and the redirect URI to register at the IdP. No secret exists to return.
        endpoints.MapGet("/api/v1/orgs/{orgId:guid}/idp", (Guid orgId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new GetIdpConfigsQuery(orgId, userId), ct);
                return Results.Json(new { items = r.Items.Select(IdpBody), redirectUri = r.RedirectUri, unlinkedMembers = r.UnlinkedMembers, scim = ScimBody(r.Scim) });
            }));

        // US-038-01 (FR-038-1, TA-4.2 #46): POST /api/v1/orgs/{orgId}/idp/{provider} — OrgAdmin only; upserts the Entra tenant/client id and writes the sso.config_changed audit row in the same transaction.
        endpoints.MapPost("/api/v1/orgs/{orgId:guid}/idp/{provider:int}", (Guid orgId, int provider, SaveIdpConfigRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new SaveIdpConfigCommand(orgId, userId, provider, req?.TenantId, req?.ClientId, ctx.Connection.RemoteIpAddress?.ToString()) { Enforced = req?.Enforced, RequiredGroup = req?.RequiredGroup }, ct);
                return Results.Json(IdpBody(r));
            }));

        // US-038-01 (FR-038-5, TA-4.2 #46): DELETE /api/v1/orgs/{orgId}/idp/{provider} — OrgAdmin only; removes the row (Enforced goes with it) and writes the audit row.
        endpoints.MapDelete("/api/v1/orgs/{orgId:guid}/idp/{provider:int}", (Guid orgId, int provider, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                await sender.Send(new DeleteIdpConfigCommand(orgId, userId, provider, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.NoContent();
            }));

        // US-039-03 (FR-039-2, TA-4.2 #49): POST /api/v1/orgs/{orgId}/scim/secret — OrgAdmin only; generates the SCIM secret or rotates it (old one valid 24 h). The plain secret is in this response only.
        endpoints.MapPost("/api/v1/orgs/{orgId:guid}/scim/secret", (Guid orgId, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                var r = await sender.Send(new RotateScimSecretCommand(orgId, userId, ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.Json(new { secret = r.Secret, scim = ScimBody(r.Status) });
            }));

        // US-039-03 (FR-039-2, EC-039-3, TA-4.2 #49): DELETE /api/v1/orgs/{orgId}/scim/secret[?scope=previous] — OrgAdmin only; turns provisioning off, or removes only the old secret.
        endpoints.MapDelete("/api/v1/orgs/{orgId:guid}/scim/secret", (Guid orgId, string? scope, HttpContext ctx, ISender sender, CancellationToken ct) =>
            RunAsync(ctx, async userId =>
            {
                if (!string.IsNullOrEmpty(scope) && scope != "previous") throw OrganizationValidationException.ForScimScopeInvalid();
                await sender.Send(new RevokeScimSecretCommand(orgId, userId, scope == "previous", ctx.Connection.RemoteIpAddress?.ToString()), ct);
                return Results.NoContent();
            }));

        return endpoints;
    }

    /// <summary>The wire shape of the SCIM provisioning state (US-039-03); never a secret or hash.</summary>
    private static object? ScimBody(ScimStatus? s) => s is null ? null : new
    {
        active = s.Active,
        previousExpiresAt = s.PreviousExpiresAtUtc is { } p ? EndpointFormatting.AsUtc(p) : (DateTime?)null,
        baseUrl = s.BaseUrl,
        lastSyncAt = s.LastSyncAtUtc is { } l ? EndpointFormatting.AsUtc(l) : (DateTime?)null,
        lastRejectedAt = s.LastRejectedAtUtc is { } r ? EndpointFormatting.AsUtc(r) : (DateTime?)null,
        stale = s.Stale,
        provisionedUsers = s.ProvisionedUsers,
        provisionedGroups = s.ProvisionedGroups,
        groups = (s.Groups ?? []).Select(x => new { name = x.Name, memberCount = x.MemberCount })
    };

    /// <summary>The wire shape of one identity-provider configuration, shared by the read (#73) and save (#46) routes.</summary>
    private static object IdpBody(IdpConfigSummary c) => new
    {
        provider = c.Provider,
        tenantId = c.TenantId,
        clientId = c.ClientId,
        enforced = c.Enforced,
        requiredGroup = c.RequiredGroup,
        createdAt = EndpointFormatting.AsUtc(c.CreatedAtUtc)
    };

    /// <summary>The wire shape of one workspace, shared by the create (#67) and list (#68) routes; limitsOverrides has the #69 shape (present keys, {} when none).</summary>
    private static object WorkspaceBody(WorkspaceSummary w) => new
    {
        id = w.Id.ToString("n"),
        name = w.Name,
        description = w.Description,
        plan = w.PlanCode,
        status = w.Status == Workspace.ActiveStatus ? "active" : "archived",
        memberCount = w.MemberCount,
        storageBytes = w.StorageBytes,
        activeTransfers = w.ActiveTransfers,
        storageAllowedBytes = w.StorageAllowedBytes,
        activeTransfersAllowed = w.ActiveTransfersAllowed,
        sentBytes30d = w.SentBytes30d,
        sentCount30d = w.SentCount30d,
        limitsOverrides = w.LimitsOverrides ?? new Dictionary<string, long>(),
        createdAt = EndpointFormatting.AsUtc(w.CreatedAtUtc)
    };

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
        catch (OrgResidencyImmutableException ex)
        {
            throw new BusinessException(ProblemCodes.ResidencyImmutable, ex.Message, ex) { Errors = [new ProblemFieldError("region", ex.Message)] };
        }
        catch (OrgSelfInviteException ex) { throw new BusinessException(ProblemCodes.SelfInvite, ex.Message, ex); }
        catch (OrgInviteRedeemedException ex) { throw new BusinessException(ProblemCodes.InviteRedeemed, ex.Message, ex); }
        catch (OrgAuditExportTooLargeException ex)
        {
            throw new BusinessException(ProblemCodes.AuditExportTooLarge, ex.Message, ex) { Errors = [new ProblemFieldError("rows", ex.Rows.ToString(CultureInfo.InvariantCulture))] };
        }
        catch (CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
        catch (OrgLastAdminException ex) { throw new BusinessException(ProblemCodes.OrgLastAdmin, ex.Message, ex); }
        catch (LinkExpiredException ex) { throw new BusinessException(ProblemCodes.LinkExpired, ex.Message, ex); }
        catch (OrganizationUserMissingException ex) { throw new BusinessException(ProblemCodes.Unauthenticated, ex.Message, ex); }
        catch (WorkspaceNameTakenException ex)
        {
            throw new BusinessException(ProblemCodes.WorkspaceNameTaken, ex.Message, ex) { Errors = [new ProblemFieldError("name", ex.ExistingName)] };
        }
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
