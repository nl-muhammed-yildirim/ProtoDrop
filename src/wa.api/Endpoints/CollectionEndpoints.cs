using MediatR;
using wa.application.Limits;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.domain.Errors;
using wa.api.Middleware;

namespace wa.api.Endpoints;

/// <summary>
/// US-025-01 (F-COL-001): the collection routes — create (TA-4.2 #25, session user, Pro+) and the anonymous public read (TA-4.2 #27).
/// Both sit behind the <c>feature.collect</c> phase gate (404 FEATURE_DISABLED while it is off).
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
                dueAt = r.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null
            }, statusCode: 200);
        }).RequireFeature(FeatureGates.Collect);

        return endpoints;
    }

    /// <summary>Maps the stored status byte to its wire name.</summary>
    /// <param name="status">The <see cref="CollectionStatus"/> byte.</param>
    /// <returns><c>open</c>, <c>pastDue</c> or <c>closed</c>.</returns>
    private static string StatusWire(byte status) =>
        status == CollectionStatus.Open ? "open" : status == CollectionStatus.PastDue ? "pastDue" : "closed";
}
