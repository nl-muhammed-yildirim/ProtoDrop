using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Albums;
using wa.domain;
using wa.domain.Errors;
using wa.api.Middleware;

namespace wa.api.Endpoints;

/// <summary>Body of POST /api/v1/albums (TA-4.2 #39).</summary>
/// <param name="Title">Album title, at most 80 characters.</param>
/// <param name="Password">Optional password; stored hashed.</param>
/// <param name="MaxSizeBytes">Optional size cap in bytes, at most the plan storage quota.</param>
internal sealed record CreateAlbumRequest(string? Title, string? Password, long? MaxSizeBytes);

/// <summary>
/// US-034-01 (F-ALB-001): the album routes — create (TA-4.2 #39, session user, Pro+), My Albums list (TA-4.2 #40) and the anonymous public read and password unlock.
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

        // TA-4.2 #40: GET /api/v1/albums — the session user's albums, newest first, cursor-paged (TA-4.1.4), same bounds as My Transfers.
        endpoints.MapGet("/api/v1/albums", async (HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);

            var limitParam = request.Query["limit"].FirstOrDefault() ?? "25";
            if (!int.TryParse(limitParam, out var limit) || limit is <= 0 or > 25)
                throw new BusinessException(ProblemCodes.Validation, "limit must be a positive integer at most 25.");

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
                    status = AlbumStatus.WireName(a.Status),
                    createdAt = EndpointFormatting.AsUtc(a.CreatedAtUtc)
                }),
                nextCursor = r.NextCursor
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Albums);

        // GET /api/v1/public/albums/{linkId}?t= — anonymous; malformed and unknown links share one 404 (AC-034-1: no expiry). A password album answers gated, title null, until ?t= carries its unlock token (US-034-02).
        endpoints.MapGet("/api/v1/public/albums/{linkId}", async (string linkId, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            var r = await sender.Send(new GetPublicAlbumQuery(linkId, request.Query["t"].FirstOrDefault()), ct);
            if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
            return Results.Json(new { title = r.Title, status = AlbumStatus.WireName(r.Status), passwordRequired = r.PasswordRequired }, statusCode: 200);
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

        return endpoints;
    }
}
