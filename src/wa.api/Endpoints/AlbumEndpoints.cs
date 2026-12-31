using System.Text.Json;
using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Errors;
using wa.api.Middleware;

namespace wa.api.Endpoints;

/// <summary>Body of POST /api/v1/albums (TA-4.2 #39).</summary>
/// <param name="Title">Album title, at most 80 characters.</param>
/// <param name="Password">Optional password; stored hashed.</param>
/// <param name="MaxSizeBytes">Optional size cap in bytes, at most the plan storage quota.</param>
internal sealed record CreateAlbumRequest(string? Title, string? Password, long? MaxSizeBytes);

/// <summary>Body of POST /api/v1/albums/{id}/contributors (US-036-01).</summary>
/// <param name="Email">Address of the person to invite.</param>
internal sealed record InviteContributorRequest(string? Email);

/// <summary>Body of POST /api/v1/albums/{id}/invite (US-035-01).</summary>
/// <param name="Emails">The typed addresses; each item may hold several, separated by commas, semicolons or whitespace.</param>
internal sealed record InviteToAlbumRequest(List<string?>? Emails);

/// <summary>Body of PATCH /api/v1/albums/{id} (US-036-04).</summary>
/// <param name="Status">The new status: <c>active</c> or <c>closed</c>; optional when a cover is given.</param>
/// <param name="CoverItemId">T-036-02-02: an item of this album to show first; optional.</param>
internal sealed record SetAlbumStatusRequest(string? Status, string? CoverItemId);

/// <summary>Body of POST /api/v1/albums/{id}/contributions/draft (TA-4.2 #42).</summary>
/// <param name="ContributorToken">The contributor link token; absent when the owner uploads.</param>
/// <param name="Files">The selected files.</param>
internal sealed record ContributionDraftRequest(string? ContributorToken, List<CreateDraftFile>? Files);

/// <summary>
/// US-034-01 (F-ALB-001): the album routes — create (TA-4.2 #39, session user, Pro+), My Albums list (TA-4.2 #40) and the anonymous public read and password unlock.
/// US-036-01 (F-ALB-003): the owner's album detail and contributor invite, the contribute page state, and the contribution draft and finalize (TA-4.2 #42/#43), which take a
/// contributor link token from the body or the owner's session.
/// US-036-04: the owner's status change (close / re-open).
/// T-036-02-02 (option A): the owner's own items and download-url routes (TA-4.2 #36/#37, no password) and the cover in the PATCH body.
/// US-035-01 (F-ALB-002): the owner's invite by email (TA-4.2 #41).
/// All sit behind the <c>feature.albums</c> phase gate (404 FEATURE_DISABLED while it is off).
/// </summary>
internal static class AlbumEndpoints
{
    /// <summary>Maps the album routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapAlbumEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TA-4.2 #39 (FR-034): POST /api/v1/albums — signed-in owner; the plan gate (403 FORBIDDEN) runs before field validation (400 VALIDATION). No expiresAt: albums do not expire.
        endpoints.MapPost("/api/v1/albums", async (CreateAlbumRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            try
            {
                var r = await sender.Send(new CreateAlbumCommand(userId, req?.Title, req?.Password, req?.MaxSizeBytes), ct);
                return Results.Json(new
                {
                    id = r.AlbumId.ToString("n"),
                    linkId = r.LinkId,
                    title = r.Title,
                    status = AlbumStatus.WireName(r.Status),
                    maxSizeBytes = r.MaxSizeBytes,
                    hasPassword = r.HasPassword,
                    createdAt = EndpointFormatting.AsUtc(r.CreatedAtUtc)
                }, statusCode: 201);
            }
            catch (AlbumForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }
            catch (AlbumValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }
        }).RequireFeature(FeatureGates.Albums);

        // TA-4.2 #40: GET /api/v1/albums — the session user's albums, newest first, cursor-paged (TA-4.1.4), same bounds as My Transfers; each row carries coverThumbUrl (T-034-01-02).
        endpoints.MapGet("/api/v1/albums", async (HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);

            var limit = ItemLimitOf(request);

            ListMyAlbumsResult r;
            try { r = await sender.Send(new ListMyAlbumsQuery(userId, request.Query["cursor"].FirstOrDefault(), limit), ct); }
            catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }

            return Results.Json(new
            {
                items = r.Items.Select(a => new
                {
                    id = a.Id.ToString("n"),
                    linkId = a.LinkId,
                    title = a.Title,
                    itemCount = a.ItemCount,
                    sizeBytes = a.SizeBytes,
                    maxSizeBytes = a.MaxSizeBytes,
                    status = AlbumStatus.WireName(a.Status),
                    createdAt = EndpointFormatting.AsUtc(a.CreatedAtUtc),
                    coverThumbUrl = a.CoverThumbUrl?.ToString()
                }),
                nextCursor = r.NextCursor
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Albums);

        // GET /api/v1/public/albums/{linkId}?t= — anonymous; malformed and unknown links share one 404 (AC-034-1: no expiry). A password album answers gated, title null, until ?t= carries its unlock token (US-034-02). ?m=1 marks a phone viewport for album_opened (US-037-01).
        endpoints.MapGet("/api/v1/public/albums/{linkId}", async (string linkId, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            var r = await sender.Send(new GetPublicAlbumQuery(linkId, request.Query["t"].FirstOrDefault(), request.Query["m"].FirstOrDefault() == "1"), ct);
            if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
            return Results.Json(new { title = r.Title, status = AlbumStatus.WireName(r.Status), passwordRequired = r.PasswordRequired }, statusCode: 200);
        }).RequireFeature(FeatureGates.Albums);

        // GET /api/v1/public/albums/{linkId}/items?t=&cursor=&limit= (US-036-02, TA-4.1.4) — anonymous, under the /api/v1/public/* WAF rate rule (TA-9.5). Cover first, then upload order; a password album without a valid ?t= answers 401.
        endpoints.MapGet("/api/v1/public/albums/{linkId}/items", async (string linkId, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            var limit = ItemLimitOf(request);

            ListAlbumItemsResult? r;
            try { r = await sender.Send(new ListAlbumItemsQuery(linkId, request.Query["t"].FirstOrDefault(), request.Query["cursor"].FirstOrDefault(), limit), ct); }
            catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }

            if (r is null) throw NotFound();
            if (r.Gated) return Unauthenticated();
            return ItemsJson(r);
        }).RequireFeature(FeatureGates.Albums);

        // GET /api/v1/public/albums/{linkId}/items/{itemId}/download-url?t= (US-036-03, TA-4.2#6 pattern) — anonymous, under the /api/v1/public/* WAF rate rule (TA-9.5).
        // One 30-minute attachment read SAS on the original; the lightbox shows it via <img>/<video> and links it as Download. Unknown item = unknown link (TA-9.6). `?platform=` marks a Download tap (album_download, US-037-03).
        endpoints.MapGet("/api/v1/public/albums/{linkId}/items/{itemId}/download-url", async (string linkId, string itemId, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            var r = await sender.Send(new GetAlbumItemUrlQuery(linkId, itemId, request.Query["t"].FirstOrDefault(), request.Query["platform"].FirstOrDefault()), ct);
            if (r is null) throw NotFound();
            if (r.Gated) return Unauthenticated();
            return Results.Json(new { url = r.Url!.ToString(), expiresAt = r.ExpiresAt!.Value }, statusCode: 200);
        }).RequireFeature(FeatureGates.Albums);

        // POST /api/v1/public/albums/{linkId}/unlock (US-034-02, D-38) — anonymous; under the /api/v1/public/* WAF rate rule (TA-9.5).
        endpoints.MapPost("/api/v1/public/albums/{linkId}/unlock", async (string linkId, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            string? password = null;
            using var ms = new MemoryStream();
            await request.Body.CopyToAsync(ms, CancellationToken.None);
            if (ms.Length > 0)
                password = RequestJson.Parse(ms, root => root.TryGetProperty("password", out var pw) ? pw.GetString() : null);

            UnlockAlbumResult r;
            try { r = await sender.Send(new UnlockAlbumCommand(linkId, password), ct); }
            catch (AlbumValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }

            return r.State switch
            {
                AlbumUnlockState.Unlocked => Results.Json(new { token = r.Token }, statusCode: 200),
                AlbumUnlockState.WrongPassword => Results.Json(ProblemWriter.Build(401, ProblemCodes.WrongPassword, ProblemCodes.TitleOf(ProblemCodes.WrongPassword)), statusCode: 401),
                _ => throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound))
            };
        }).RequireFeature(FeatureGates.Albums);

        MapContributionRoutes(endpoints);
        return endpoints;
    }

    private static void MapContributionRoutes(IEndpointRouteBuilder endpoints)
    {
        // US-036-01 (AC-036-5): POST /api/v1/albums/{id}/contributors — owner only; answers the link row id and expiry, never the token.
        endpoints.MapPost("/api/v1/albums/{id}/contributors", async (string id, InviteContributorRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (SessionUser(ctx) is not { } userId) return Unauthenticated();
            var albumId = AlbumIdOf(id);
            return await Guard(async () =>
            {
                var r = await sender.Send(new InviteAlbumContributorCommand(userId, albumId, req?.Email), ct);
                return Results.Json(new { id = r.Id.ToString("n"), expiresAt = EndpointFormatting.AsUtc(r.ExpiresAtUtc) }, statusCode: 201);
            });
        }).RequireFeature(FeatureGates.Albums);

        // US-035-01 (TA-4.2 #41, FR-035-1): POST /api/v1/albums/{id}/invite — owner only; body { emails[] } -> 202 { id, invited }. Open or closed album (closed = no new uploads).
        endpoints.MapPost("/api/v1/albums/{id}/invite", async (string id, InviteToAlbumRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (SessionUser(ctx) is not { } userId) return Unauthenticated();
            var albumId = AlbumIdOf(id);
            return await Guard(async () =>
            {
                var r = await sender.Send(new InviteToAlbumCommand(userId, albumId, req?.Emails ?? []), ct);
                return Results.Json(new { id = r.AlbumId.ToString("n"), invited = r.Invited }, statusCode: 202);
            });
        }).RequireFeature(FeatureGates.Albums);

        // US-036-01: GET /api/v1/albums/{id} — the owner's album detail. The guid constraint keeps it apart from the 8-char link id routes.
        endpoints.MapGet("/api/v1/albums/{id:guid}", async (Guid id, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (SessionUser(ctx) is not { } userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetMyAlbumQuery(userId, id), ct);
                return Results.Json(new
                {
                    id = r.Id.ToString("n"),
                    linkId = r.LinkId,
                    title = r.Title,
                    status = AlbumStatus.WireName(r.Status),
                    itemCount = r.ItemCount,
                    sizeBytes = r.SizeBytes,
                    maxSizeBytes = r.MaxSizeBytes,
                    limits = new { maxTransferSize = r.MaxTransferSize, maxSingleFile = r.MaxSingleFile, maxEmails = r.MaxEmails }
                }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Albums);

        // T-036-02-02 (TA-4.2 #36, option A): GET /api/v1/albums/{id}/items?cursor=&limit= — owner only, no password; same shape and paging as the public items route, cover first.
        endpoints.MapGet("/api/v1/albums/{id:guid}/items", async (Guid id, HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (SessionUser(ctx) is not { } userId) return Unauthenticated();
            var limit = ItemLimitOf(request);
            return await Guard(async () =>
            {
                ListAlbumItemsResult r;
                try { r = await sender.Send(new ListMyAlbumItemsQuery(userId, id, request.Query["cursor"].FirstOrDefault(), limit), ct); }
                catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
                return ItemsJson(r);
            });
        }).RequireFeature(FeatureGates.Albums);

        // T-036-02-02 (TA-4.2 #37, option A): GET /api/v1/albums/{id}/items/{itemId}/download-url?platform= — owner only; the same 30-minute attachment read SAS as the public route.
        endpoints.MapGet("/api/v1/albums/{id:guid}/items/{itemId}/download-url", async (Guid id, string itemId, HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (SessionUser(ctx) is not { } userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetMyAlbumItemUrlQuery(userId, id, itemId, request.Query["platform"].FirstOrDefault()), ct) ?? throw NotFound();
                return Results.Json(new { url = r.Url!.ToString(), expiresAt = r.ExpiresAt!.Value }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Albums);

        // US-036-04 (FR-036-6, AC-036-4): PATCH /api/v1/albums/{id} — owner only; body { status?: "active" | "closed", coverItemId? } -> 200 { id, status } (T-036-02-02: a cover-only body answers the current status).
        // Same status = 200 no-op without an event; unknown/foreign/malformed id = 404; links are not revoked, so a re-open brings them back.
        endpoints.MapPatch("/api/v1/albums/{id}", async (string id, SetAlbumStatusRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (SessionUser(ctx) is not { } userId) return Unauthenticated();
            var albumId = AlbumIdOf(id);
            return await Guard(async () =>
            {
                var r = await sender.Send(new SetAlbumStatusCommand(userId, albumId, req?.Status, req?.CoverItemId), ct);
                return Results.Json(new { id = r.AlbumId.ToString("n"), status = AlbumStatus.WireName(r.Status) }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Albums);

        // US-036-01: GET /api/v1/public/albums/{linkId}/contribute?t= — anonymous; under the /api/v1/public/* WAF rate rule (TA-9.5).
        endpoints.MapGet("/api/v1/public/albums/{linkId}/contribute", async (string linkId, HttpRequest request, ISender sender, CancellationToken ct) =>
            await Guard(async () =>
            {
                var r = await sender.Send(new GetContributeStateQuery(linkId, request.Query["t"].FirstOrDefault()), ct);
                return Results.Json(new
                {
                    albumId = r.AlbumId.ToString("n"),
                    title = r.Title,
                    status = AlbumStatus.WireName(r.Status),
                    contributorName = r.ContributorName,
                    limits = new { maxTransferSize = r.MaxTransferSize, maxSingleFile = r.MaxSingleFile }
                }, statusCode: 200);
            })).RequireFeature(FeatureGates.Albums);

        // TA-4.2 #42: POST /api/v1/albums/{id}/contributions/draft — contributor link token or owner session; stateless like the transfer draft.
        endpoints.MapPost("/api/v1/albums/{id}/contributions/draft", async (string id, ContributionDraftRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            var albumId = AlbumIdOf(id);
            var command = new CreateContributionDraftCommand(albumId, req?.ContributorToken, SessionUser(ctx), req?.Files ?? []);
            return await Guard(async () =>
            {
                var r = await sender.Send(command, ct);
                return Results.Json(new { draftId = r.DraftId.ToString("n"), expiresInSec = r.ExpiresInSec, thumbMaxBytes = r.ThumbMaxBytes, files = r.Files.Select(f => new { fileId = f.FileId.ToString("n"), uploadUrl = f.UploadUrl.ToString(), thumbFileId = f.ThumbFileId.ToString("n"), thumbUploadUrl = f.ThumbUploadUrl.ToString() }) }, statusCode: 201);
            }, contributor: !string.IsNullOrEmpty(command.ContributorToken));
        }).RequireFeature(FeatureGates.Albums);

        // TA-4.2 #43: POST /api/v1/albums/{id}/contributions/draft/{draftId}/finalize — idempotent through the Idempotency-Key middleware.
        endpoints.MapPost("/api/v1/albums/{id}/contributions/draft/{draftId}/finalize", async (string id, string draftId, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            var albumId = AlbumIdOf(id);
            if (!Guid.TryParse(draftId, out var draft)) throw NotFound();

            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms, CancellationToken.None);
            var userId = SessionUser(ctx);
            var command = RequestJson.Parse(ms, root => // unreadable body -> 400 VALIDATION (TA-4.1.3)
                new FinalizeContributionCommand(albumId, draft, OptionalString(root, "contributorToken"), userId, OptionalString(root, "contributorName"), RequestJson.FinalizeFiles(root), ThumbsOf(root)));

            return await Guard(async () =>
            {
                var r = await sender.Send(command, ct);
                return Results.Json(new { items = r.ItemIds.Select(i => new { id = i.ToString("n") }) }, statusCode: 201);
            }, contributor: !string.IsNullOrEmpty(command.ContributorToken));
        }).RequireFeature(FeatureGates.Albums);
    }

    /// <summary>Reads the optional <c>files[i].thumbFileId</c> (US-036-02). A row without a valid pair is skipped: a thumbnail never blocks its original (D-39).</summary>
    private static Dictionary<Guid, Guid> ThumbsOf(JsonElement root)
    {
        var thumbs = new Dictionary<Guid, Guid>();
        foreach (var e in root.GetProperty("files").EnumerateArray())
        {
            if (e.TryGetProperty("fileId", out var f) && f.ValueKind == JsonValueKind.String && Guid.TryParse(f.GetString(), out var fileId)
                && e.TryGetProperty("thumbFileId", out var t) && t.ValueKind == JsonValueKind.String && Guid.TryParse(t.GetString(), out var thumbFileId))
                thumbs[fileId] = thumbFileId;
        }

        return thumbs;
    }

    private static Guid? SessionUser(HttpContext ctx) => ctx.Items[SessionMiddleware.SessionUserIdKey] as Guid?;

    private static IResult Unauthenticated() =>
        Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);

    /// <summary>Reads the page size of an items route: default 25, 1 to 25 (TA-4.1.4).</summary>
    private static int ItemLimitOf(HttpRequest request)
    {
        var limitParam = request.Query["limit"].FirstOrDefault() ?? "25";
        if (!int.TryParse(limitParam, out var limit) || limit is <= 0 or > 25)
            throw new BusinessException(ProblemCodes.Validation, "limit must be a positive integer at most 25.");
        return limit;
    }

    /// <summary>The wire shape of one page of album items, shared by the public and the owner route.</summary>
    private static IResult ItemsJson(ListAlbumItemsResult r) =>
        Results.Json(new
        {
            items = r.Items.Select(i => new
            {
                id = i.Id.ToString("n"),
                name = i.Name,
                contentType = i.ContentType,
                sizeBytes = i.SizeBytes,
                isCover = i.IsCover,
                thumbUrl = i.ThumbUrl?.ToString()
            }),
            nextCursor = r.NextCursor
        }, statusCode: 200);

    private static BusinessException NotFound() => new(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

    private static Guid AlbumIdOf(string id) => Guid.TryParse(id, out var albumId) ? albumId : throw NotFound();

    private static string? OptionalString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Runs an album use case and maps its refusals to problem codes. A contributor never sees the owner's quota numbers.</summary>
    private static async Task<IResult> Guard(Func<Task<IResult>> run, bool contributor = false)
    {
        try
        {
            return await run();
        }
        catch (AlbumContributionException ex)
        {
            return ex.Reason switch
            {
                AlbumContributionReason.Unauthenticated => Unauthenticated(),
                AlbumContributionReason.LinkUpdated => throw new BusinessException(ProblemCodes.LinkExpired, ex.Message, ex),
                AlbumContributionReason.Closed => throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex),
                AlbumContributionReason.Full => throw new BusinessException(ProblemCodes.TransferSizeExceeded, ex.Message, ex),
                _ => throw NotFound()
            };
        }
        catch (AlbumValidationException ex)
        {
            throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
        }
        catch (TransferSizeExceededException ex) { throw new BusinessException(ProblemCodes.TransferSizeExceeded, ex.Message); }
        catch (StorageQuotaExceededException ex) { throw new BusinessException(ProblemCodes.StorageQuotaExceeded, contributor ? "This album cannot take more files right now." : ex.Message); }
        catch (BlobSizeMismatchException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
    }
}
