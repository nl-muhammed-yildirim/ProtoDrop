using MediatR;
using System.Text.Json;
using wa.application.Limits;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Errors;
using wa.api.Middleware;

namespace wa.api.Endpoints;

/// <summary>
/// US-025-01 (F-COL-001): the collection routes — create (TA-4.2 #25, session user, Pro+) and the anonymous public read (TA-4.2 #27).
/// US-026-01 (F-COL-002): the anonymous submission draft (TA-4.2 #28) and finalize (TA-4.2 #29).
/// US-027-01 (F-COL-003): the owner entry list (TA-4.2 #30).
/// US-027-03: owner entry status change (TA-4.2 #31). US-027-02: per-entry zip (TA-4.2 #33). US-028-03: owner re-open (TA-4.2 #32). All sit behind the <c>feature.collect</c> phase gate (404 FEATURE_DISABLED while it is off).
/// </summary>
internal static class CollectionEndpoints
{
    /// <summary>Maps the collection routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapCollectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TA-4.2 #25 (FR-025-1/4): POST /api/v1/collections — signed-in owner; the plan gate (403 FORBIDDEN) runs before field validation (400 VALIDATION).
        endpoints.MapPost("/api/v1/collections", async (CreateCollectionRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            try
            {
                var r = await sender.Send(new CreateCollectionCommand(userId, req?.Title, req?.Description, req?.RequireName, req?.RequireEmail, req?.RequireFiles, req?.DueAt), ct);
                return Results.Json(new
                {
                    id = r.CollectionId.ToString("n"),
                    linkId = r.LinkId,
                    title = r.Title,
                    description = r.Description,
                    status = StatusWire(r.Status),
                    dueAt = r.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null,
                    createdAt = EndpointFormatting.AsUtc(r.CreatedAtUtc),
                    requireName = r.RequireName,
                    requireEmail = r.RequireEmail,
                    requireFiles = r.RequireFiles
                }, statusCode: 201);
            }
            catch (CollectionForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }
            catch (CollectionValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #30 (FR-027-1/5, US-027-01): owner-only entry list; foreign, unknown and malformed ids share one 404 NOT_FOUND. US-027-04: q search (ranked, search cursor, Q_TOO_LONG) + status filter. US-028-02: each item carries a computed `late` flag.
        endpoints.MapGet("/api/v1/collections/{id}/entries", async (string id, HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);

            var limit = ListEntriesQuery.PageSize;
            var limitParam = request.Query["limit"].FirstOrDefault();
            if (limitParam is not null && (!int.TryParse(limitParam, out limit) || limit is <= 0 or > ListEntriesQuery.PageSize))
                throw new BusinessException(ProblemCodes.Validation, "limit must be a positive integer at most 25.");
            if (!Guid.TryParse(id, out var collectionId))
                throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
            if (!EntrySearch.TryParseStatusFilter(request.Query["status"].FirstOrDefault(), out var statusFilter))
                throw new BusinessException(ProblemCodes.Validation, "status must be one of all / received / accepted / declined / done.");

            ListEntriesResult? r;
            try { r = await sender.Send(new ListEntriesQuery(userId, collectionId, request.Query["cursor"].FirstOrDefault(), limit, request.Query["q"].FirstOrDefault(), statusFilter), ct); }
            catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
            catch (wa.domain.Transfers.SearchTermTooLongException ex) { throw new BusinessException(ProblemCodes.QTooLong, ex.Message, ex); }
            if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

            return Results.Json(new
            {
                collection = new
                {
                    id = r.Collection.Id.ToString("n"),
                    title = r.Collection.Title,
                    linkId = r.Collection.LinkId,
                    status = StatusWire(r.Collection.Status),
                    dueAt = r.Collection.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null,
                    graceEndsAt = r.Collection.DueAtUtc is { } g ? EndpointFormatting.AsUtc(CollectionLifecycle.GraceEndsAtUtc(g)) : (DateTime?)null, // US-028-01
                    closedAt = r.Collection.ClosedAtUtc is { } closed ? EndpointFormatting.AsUtc(closed) : (DateTime?)null // US-028-03: the dashboard chip "Closed {date}"
                },
                total = r.Total,
                items = r.Items.Select(e => new
                {
                    id = e.Id.ToString("n"),
                    senderName = e.SenderName,
                    senderEmail = e.SenderEmail,
                    fileCount = e.FileCount,
                    sizeBytes = e.SizeBytes,
                    status = EntryStatusWire(e.Status),
                    submittedAt = EndpointFormatting.AsUtc(e.CreatedAtUtc),
                    late = CollectionLifecycle.IsLate(e.CreatedAtUtc, r.Collection.DueAtUtc) // US-028-02 (FR-028-2): computed, no column
                }),
                nextCursor = r.NextCursor
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #31 (FR-027-3, US-027-03): owner-only status change; foreign/unknown/malformed/cross-collection ids share one 404 NOT_FOUND; Done is terminal (400 VALIDATION field status).
        endpoints.MapPatch("/api/v1/collections/{id}/entries/{entryId}", async (string id, string entryId, SetEntryStatusRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            if (!Guid.TryParse(id, out var collectionId) || !Guid.TryParse(entryId, out var entryGuid))
                throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

            SetEntryStatusResult? r;
            try { r = await sender.Send(new SetEntryStatusCommand(userId, collectionId, entryGuid, req?.Status), ct); }
            catch (CollectionValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }
            if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

            return Results.Json(new { id = r.EntryId.ToString("n"), status = EntryStatusWire(r.Status) }, statusCode: 200);
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #32 (FR-028-4, US-028-03): owner-only re-open, any status -> Open; optional new future dueAt, none clears the old one; already open = 200 no-op. Same 404 rules as #31; no plan gate (D-23 gates create only).
        endpoints.MapPost("/api/v1/collections/{id}/reopen", async (string id, ReopenCollectionRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            if (!Guid.TryParse(id, out var collectionId))
                throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

            ReopenCollectionResult? r;
            try { r = await sender.Send(new ReopenCollectionCommand(userId, collectionId, req?.DueAt), ct); }
            catch (CollectionValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }
            if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

            return Results.Json(new
            {
                id = r.CollectionId.ToString("n"),
                status = StatusWire(r.Status),
                dueAt = r.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null,
                graceEndsAt = r.DueAtUtc is { } g ? EndpointFormatting.AsUtc(CollectionLifecycle.GraceEndsAtUtc(g)) : (DateTime?)null
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #33 (FR-027-2, US-027-02): owner-only per-entry zip; 200 {url} | 202 {pollAfterSec}; same 404 rules as #31; 0-file entry is NOT_FOUND.
        endpoints.MapGet("/api/v1/collections/{id}/entries/{entryId}/download-all-url", async (string id, string entryId, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
                return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
            if (!Guid.TryParse(id, out var collectionId) || !Guid.TryParse(entryId, out var entryGuid))
                throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

            var r = await sender.Send(new GetEntryZipUrlQuery(userId, collectionId, entryGuid), ct);
            return r.State switch
            {
                EntryZipState.Ok => Results.Json(new { url = r.Url!.ToString() }, statusCode: 200),
                EntryZipState.Generating => Results.Json(new { pollAfterSec = r.PollAfterSec!.Value }, statusCode: 202),
                EntryZipState.TooLarge => throw new BusinessException(ProblemCodes.TransferSizeExceeded, "This submission is larger than the zip limit of the plan."),
                EntryZipState.StorageUnavailable => Results.Json(ProblemWriter.Build(503, ProblemCodes.Internal, "A required component is unreachable."), statusCode: 503),
                _ => throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound))
            };
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #27 (proposed): GET /api/v1/public/collections/{linkId} — anonymous, title + description + field setup + due state; malformed and unknown links share one 404.
        endpoints.MapGet("/api/v1/public/collections/{linkId}", async (string linkId, ISender sender, CancellationToken ct) =>
        {
            var r = await sender.Send(new GetPublicCollectionQuery(linkId), ct);
            if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
            return Results.Json(new
            {
                title = r.Title,
                description = r.Description,
                requireName = r.RequireName,
                requireEmail = r.RequireEmail,
                requireFiles = r.RequireFiles,
                status = StatusWire(r.Status),
                dueAt = r.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null,
                graceEndsAt = r.DueAtUtc is { } g ? EndpointFormatting.AsUtc(CollectionLifecycle.GraceEndsAtUtc(g)) : (DateTime?)null, // US-028-01: due + D-29 grace; the client shows it on a pastDue collection
                limits = new { maxTransferSize = r.MaxTransferSize, maxSingleFile = r.MaxSingleFile } // FR-026-4: the owner plan size limits, for the client pre-check (AC-026-3).
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #28 (FR-026-1/4): POST /api/v1/public/collections/{linkId}/submissions/draft — anonymous; stateless like the transfer draft (EC-026-4).
        endpoints.MapPost("/api/v1/public/collections/{linkId}/submissions/draft", async (string linkId, CreateSubmissionDraftRequest? req, ISender sender, CancellationToken ct) =>
        {
            CreateDraftResult? result;
            try
            {
                result = await sender.Send(new CreateSubmissionDraftCommand(linkId, req?.Files ?? []), ct);
            }
            catch (TransferSizeExceededException ex) { throw new BusinessException(ProblemCodes.TransferSizeExceeded, ex.Message); }
            catch (CollectionClosedException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }

            if (result is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
            return Results.Json(new { draftId = result.DraftId.ToString("n"), expiresInSec = result.ExpiresInSec, files = result.Files.Select(f => new { fileId = f.FileId.ToString("n"), uploadUrl = f.UploadUrl.ToString() }) }, statusCode: 201);
        }).RequireFeature(FeatureGates.Collect);

        // TA-4.2 #29 (FR-026-1/2/5/6): POST /api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize — anonymous; idempotent through the Idempotency-Key middleware.
        endpoints.MapPost("/api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize", async (string linkId, Guid draftId, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            FinalizeSubmissionCommand command;
            try
            {
                using var ms = new MemoryStream();
                await request.Body.CopyToAsync(ms, CancellationToken.None);
                ms.Position = 0;
                using var bodyDoc = JsonDocument.Parse(ms);
                var root = bodyDoc.RootElement;
                var files = root.GetProperty("files").EnumerateArray().Select(e => new FinalizeFile
                {
                    FileId = Guid.Parse(e.GetProperty("fileId").GetString()!),
                    Name = e.GetProperty("name").GetString()!,
                    SizeBytes = e.GetProperty("sizeBytes").GetInt64(),
                    ContentType = e.TryGetProperty("contentType", out var contentType) ? contentType.GetString() : null,
                    Retries = e.TryGetProperty("retries", out var retries) ? retries.GetInt32() : 0
                }).ToList();
                var senderName = root.TryGetProperty("senderName", out var sn) && sn.ValueKind == JsonValueKind.String ? sn.GetString() : null;
                var senderEmail = root.TryGetProperty("senderEmail", out var se) && se.ValueKind == JsonValueKind.String ? se.GetString() : null;
                command = new FinalizeSubmissionCommand(linkId, draftId, senderName, senderEmail, files);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
            {
                throw new BusinessException(ProblemCodes.Validation, "Request body is not a valid submission.", ex);
            }

            try
            {
                var r = await sender.Send(command, ct);
                if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    entryId = r.EntryId.ToString("n"),
                    status = EntryStatusWire(r.Status),
                    fileCount = r.FileCount,
                    sizeBytes = r.SizeBytes,
                    collectorName = r.CollectorName
                }, statusCode: 201);
            }
            catch (TransferSizeExceededException ex) { throw new BusinessException(ProblemCodes.TransferSizeExceeded, ex.Message); }
            catch (BlobSizeMismatchException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
            catch (CollectionValidationException ex)
            {
                throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
            }
        }).RequireFeature(FeatureGates.Collect);

        return endpoints;
    }

    /// <summary>Maps the stored status byte to its wire name.</summary>
    /// <param name="status">The <see cref="CollectionStatus"/> byte.</param>
    /// <returns><c>open</c>, <c>pastDue</c> or <c>closed</c>.</returns>
    private static string StatusWire(byte status) => CollectionStatus.WireName(status);

    /// <summary>Maps the stored entry status byte to its wire name.</summary>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte.</param>
    /// <returns><c>received</c>, <c>accepted</c>, <c>declined</c> or <c>done</c>.</returns>
    private static string EntryStatusWire(byte status) => EntryStatusRules.WireName(status);
}
