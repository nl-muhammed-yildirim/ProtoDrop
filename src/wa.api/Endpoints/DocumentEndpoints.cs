using System.Text.Json;
using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Documents;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Errors;
using wa.api.Middleware;

namespace wa.api.Endpoints;

/// <summary>Body of POST /api/v1/documents/draft (US-030-01).</summary>
/// <param name="Files">The selected file; exactly one PDF.</param>
internal sealed record CreateDocumentDraftRequest(List<CreateDraftFile>? Files);

/// <summary>Body of POST /api/v1/sign/{linkId}/sign/{token}/decline (US-031-03).</summary>
/// <param name="Reason">Optional reason, at most 200 characters; blank counts as none.</param>
internal sealed record DeclineDocumentRequest(string? Reason);

/// <summary>
/// US-030-01 (F-SGN-001): the send-for-signature routes — the stateless upload draft, create (the document and its ordered signers), the sender's document list, tracking read and void.
/// All sit behind the <c>feature.sign</c> phase gate (404 FEATURE_DISABLED while it is off) and need a session; the Pro-plan gate (403 FORBIDDEN) runs in the handlers (D-40).
/// </summary>
internal static class DocumentEndpoints
{
    /// <summary>Maps the document routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // POST /api/v1/documents/draft — signed-in owner; stateless like the transfer draft; mints one staging upload SAS.
        endpoints.MapPost("/api/v1/documents/draft", async (CreateDocumentDraftRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new CreateDocumentDraftCommand(userId, req?.Files ?? []), ct);
                return Results.Json(new
                {
                    draftId = r.DraftId.ToString("n"),
                    expiresInSec = r.ExpiresInSec,
                    files = r.Files.Select(f => new { fileId = f.FileId.ToString("n"), uploadUrl = f.UploadUrl.ToString() })
                }, statusCode: 201);
            });
        }).RequireFeature(FeatureGates.Sign);

        // POST /api/v1/documents — creates the document and its signers, then emails the first signer through the document.created event. Idempotent through the Idempotency-Key middleware.
        endpoints.MapPost("/api/v1/documents", async (HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();

            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms, CancellationToken.None);
            var command = RequestJson.Parse(ms, root => // unreadable body -> 400 VALIDATION (TA-4.1.3)
                new CreateDocumentCommand(
                    userId,
                    Guid.Parse(root.GetProperty("draftId").GetString()!),
                    RequestJson.FinalizeFiles(root),
                    OptionalString(root, "title"),
                    SignersOf(root)));

            return await Guard(async () =>
            {
                var r = await sender.Send(command, ct);
                return Results.Json(new
                {
                    id = r.Id.ToString("n"),
                    linkId = r.LinkId,
                    title = r.Title,
                    status = DocumentStatus.WireName(r.Status),
                    signerCount = r.SignerCount,
                    createdAt = EndpointFormatting.AsUtc(r.CreatedAtUtc)
                }, statusCode: 201);
            });
        }).RequireFeature(FeatureGates.Sign);

        // TA-4.2 #72 (T-030-01-02): GET /api/v1/documents — the session user's documents, newest first, cursor-paged (TA-4.1.4), same bounds as My Albums (#40).
        endpoints.MapGet("/api/v1/documents", async (HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();

            var limitParam = request.Query["limit"].FirstOrDefault() ?? "25";
            if (!int.TryParse(limitParam, out var limit) || limit is <= 0 or > 25)
                throw new BusinessException(ProblemCodes.Validation, "limit must be a positive integer at most 25.");

            ListMyDocumentsResult r;
            try { r = await sender.Send(new ListMyDocumentsQuery(userId, request.Query["cursor"].FirstOrDefault(), limit), ct); }
            catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }

            return Results.Json(new
            {
                items = r.Items.Select(d => new
                {
                    id = d.Id.ToString("n"),
                    linkId = d.LinkId,
                    title = d.Title,
                    status = DocumentStatus.WireName(d.Status),
                    signedCount = d.SignedCount,
                    signerCount = d.SignerCount,
                    createdAt = EndpointFormatting.AsUtc(d.CreatedAtUtc)
                }),
                nextCursor = r.NextCursor
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Sign);

        // GET /api/v1/sign/{linkId} — the sender's tracking read and its activity timeline (US-032-01); a malformed, unknown or foreign link answers 404.
        endpoints.MapGet("/api/v1/sign/{linkId}", async (string linkId, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetDocumentTrackingQuery(userId, linkId), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    id = r.Id.ToString("n"),
                    linkId = r.LinkId,
                    title = r.Title,
                    status = DocumentStatus.WireName(r.Status),
                    createdAt = EndpointFormatting.AsUtc(r.CreatedAtUtc),
                    signers = r.Signers.Select(s => new
                    {
                        order = s.Order,
                        email = s.Email,
                        status = DocumentRecipientStatus.WireName(s.Status),
                        turn = DocumentSigningChain.WireName(s.Turn),
                        signedAt = s.SignedAtUtc is { } at ? EndpointFormatting.AsUtc(at) : (DateTime?)null,
                        declineReason = s.DeclineReason,
                        method = s.Method
                    }),
                    activity = r.Activity.Select(a => new { type = AuditEntryType.WireName(a.Type), actor = a.ActorEmail, at = EndpointFormatting.AsUtc(a.AtUtc) })
                }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Sign);

        // GET /api/v1/sign/{linkId}/sign/{token} — the signer's state read (US-031-04). Anonymous: the token is the permission (TA-4.2).
        // A bad token, an unknown link, a foreign signer and a draft all answer 404 so the route is no oracle.
        // The active state also carries documentUrl: a 30-minute read link to the source PDF (T-031-01-02); null otherwise.
        endpoints.MapGet("/api/v1/sign/{linkId}/sign/{token}", async (string linkId, string token, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetSignerStateQuery(linkId, token, ctx.Connection.RemoteIpAddress?.ToString(), ctx.Request.Headers.UserAgent.ToString()), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    state = SignerPageStates.WireName(r.State),
                    linkId = r.LinkId,
                    title = r.Title,
                    waitingFor = r.WaitingFor,
                    senderName = r.SenderName,
                    signedAt = r.SignedAtUtc is { } at ? EndpointFormatting.AsUtc(at) : (DateTime?)null,
                    documentUrl = r.DocumentUrl?.ToString()
                }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Sign);

        // POST /api/v1/documents/{id}/void — the owner voids a document in flight (US-030-04, TA-4.2 endpoint 36). {id} is the 32-hex document id of the tracking read.
        // Always 200 on success, also for a repeat void; a completed or declined document answers 409 SIGN_STATE_CHANGED (EC-030-4); a bad, unknown or foreign id answers 404.
        endpoints.MapPost("/api/v1/documents/{id}/void", async (string id, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new VoidDocumentCommand(userId, id), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    id = r.Id.ToString("n"),
                    linkId = r.LinkId,
                    status = DocumentStatus.WireName(DocumentStatus.Voided)
                }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Sign);

        // GET /api/v1/documents/{id}/final — the owner's signed document (US-033-01, FR-033-1, TA-4.2). 200 { url } (fresh 30-minute read SAS per click, D-40) | 202 { pollAfterSec };
        // a bad, unknown, foreign or not-Completed (e.g. voided, EC-033-4) id answers 404; a 503 from blob storage answers 503 INTERNAL;
        // a completed document deleted after retention answers 410 LINK_EXPIRED to its former owner (EC-033-3).
        endpoints.MapGet("/api/v1/documents/{id}/final", async (string id, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetDocumentFinalUrlQuery(userId, id), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return r.State switch
                {
                    DocumentFinalState.Ok => Results.Json(new { url = r.Url!.ToString() }, statusCode: 200),
                    DocumentFinalState.Generating => Results.Json(new { pollAfterSec = r.PollAfterSec!.Value }, statusCode: 202),
                    DocumentFinalState.StorageUnavailable => Results.Json(ProblemWriter.Build(503, ProblemCodes.Internal, "A required component is unreachable."), statusCode: 503),
                    DocumentFinalState.Expired => Results.Json(ProblemWriter.Build(410, ProblemCodes.LinkExpired, "The final document has expired."), statusCode: 410),
                    _ => throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound))
                };
            });
        }).RequireFeature(FeatureGates.Sign);

        // GET /api/v1/sign/{linkId}/final/{token} — a party's signed document (US-033-02, D-40). Anonymous: the token is the permission; 200 { url } (fresh 30-minute SAS per click) | 202 { pollAfterSec } | 404 | 410 (deleted after retention, EC-033-3) | 503.
        endpoints.MapGet("/api/v1/sign/{linkId}/final/{token}", async (string linkId, string token, ISender sender, CancellationToken ct) =>
        {
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetPartyFinalUrlQuery(linkId, token), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return r.State switch
                {
                    DocumentFinalState.Ok => Results.Json(new { url = r.Url!.ToString() }, statusCode: 200),
                    DocumentFinalState.Generating => Results.Json(new { pollAfterSec = r.PollAfterSec!.Value }, statusCode: 202),
                    DocumentFinalState.StorageUnavailable => Results.Json(ProblemWriter.Build(503, ProblemCodes.Internal, "A required component is unreachable."), statusCode: 503),
                    DocumentFinalState.Expired => Results.Json(ProblemWriter.Build(410, ProblemCodes.LinkExpired, "The final document has expired."), statusCode: 410),
                    _ => throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound))
                };
            });
        }).RequireFeature(FeatureGates.Sign);

        // POST /api/v1/sign/{linkId}/sign/{token}/signature?method=draw|type|upload — the signer signs (US-031-01, TA-4.2 endpoint 37). Anonymous: the token is the permission.
        // The body is the raw image; the request Content-Type is ignored because the handler sniffs the bytes. 201 when stored, 200 when the signer had already signed (EC-031-1).
        endpoints.MapPost("/api/v1/sign/{linkId}/sign/{token}/signature", async (string linkId, string token, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            return await Guard(async () =>
            {
                var r = await sender.Send(new SignDocumentCommand(linkId, token, ctx.Request.Query["method"].ToString(), ctx.Request.Body, ctx.Connection.RemoteIpAddress?.ToString(), ctx.Request.Headers.UserAgent.ToString()), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    state = SignerPageStates.WireName(SignerPageState.Signed),
                    linkId = r.LinkId,
                    title = r.Title,
                    waitingFor = (string?)null,
                    senderName = (string?)null,
                    signedAt = EndpointFormatting.AsUtc(r.SignedAtUtc)
                }, statusCode: r.Created ? 201 : 200);
            });
        }).RequireFeature(FeatureGates.Sign);

        // POST /api/v1/sign/{linkId}/sign/{token}/decline — the signer declines (US-031-03, TA-4.2 endpoint 38). Anonymous: the token is the permission.
        // The body is optional ({ reason }). Always 200: a decline creates no resource, and a repeat decline is the same terminal state.
        endpoints.MapPost("/api/v1/sign/{linkId}/sign/{token}/decline", async (string linkId, string token, DeclineDocumentRequest? body, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            return await Guard(async () =>
            {
                var r = await sender.Send(new DeclineDocumentCommand(linkId, token, body?.Reason, ctx.Connection.RemoteIpAddress?.ToString(), ctx.Request.Headers.UserAgent.ToString()), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    state = SignerPageStates.WireName(SignerPageState.Declined),
                    linkId = r.LinkId,
                    title = r.Title,
                    waitingFor = (string?)null,
                    senderName = (string?)null,
                    signedAt = (DateTime?)null
                }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Sign);

        return endpoints;
    }

    private static IResult Unauthenticated() =>
        Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);

    private static string? OptionalString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Reads <c>signers</c>, an array of address strings in signing order. A missing or non-array value reads as empty, which the handler refuses.</summary>
    private static List<string?> SignersOf(JsonElement root)
    {
        var signers = new List<string?>();
        if (!root.TryGetProperty("signers", out var array) || array.ValueKind != JsonValueKind.Array) return signers;
        foreach (var e in array.EnumerateArray())
            signers.Add(e.ValueKind == JsonValueKind.String ? e.GetString() : null);
        return signers;
    }

    /// <summary>Runs a document use case and maps its refusals to problem codes.</summary>
    private static async Task<IResult> Guard(Func<Task<IResult>> run)
    {
        try
        {
            return await run();
        }
        catch (DocumentForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }
        catch (DocumentValidationException ex)
        {
            throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
        }
        catch (SignStateChangedException ex) { throw new BusinessException(ProblemCodes.SignStateChanged, ex.Message, ex); }
        catch (SignatureTooLargeException ex) { throw new BusinessException(ProblemCodes.SignatureTooLarge, ex.Message, ex); }
        catch (TransferSizeExceededException ex) { throw new BusinessException(ProblemCodes.TransferSizeExceeded, ex.Message); }
        catch (BlobSizeMismatchException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
    }
}
