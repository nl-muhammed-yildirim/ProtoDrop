using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MediatR;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Scim;
using wa.domain.Scim;

namespace wa.api.Endpoints;

/// <summary>
/// US-039-01 (F-ENT-002, FR-039-3 to FR-039-8): the SCIM 2.0 User routes <c>/scim/{orgSlug}/Users</c> (TA-4.2 #48). The bearer filter
/// (US-039-03) authenticates every call and stores the organization id; each handler reads only that id, so one organization never reaches
/// another's resources. Errors use the RFC 7644 shape (<see cref="ScimErrorWriter"/>), never Problem+JSON.
/// </summary>
internal static partial class ScimEndpoints
{
    /// <summary>Maps the SCIM User routes.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same <paramref name="endpoints"/>, so calls can be chained.</returns>
    public static IEndpointRouteBuilder MapScimEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var g = endpoints.MapGroup("/scim/{orgSlug}").AddEndpointFilter<ScimBearerFilter>();

        g.MapPost("/Users", (HttpContext ctx, ISender sender) => RunAsync(ctx, write: true, async (orgId, slug) =>
        {
            var root = await ReadBodyAsync(ctx);
            if (!ScimUserJson.TryReadUser(root, out var write, out var error)) throw ScimRequestException.InvalidValue(error);
            var created = await sender.Send(new ScimCreateUserCommand(orgId, slug, write!), ctx.RequestAborted);
            var location = LocationOf(ctx, slug, created.Id);
            ctx.Response.Headers.Location = location;
            return Json(StatusCodes.Status201Created, ScimUserJson.Write(created, location));
        }));

        g.MapGet("/Users", (HttpContext ctx, ISender sender) => RunAsync(ctx, write: false, async (orgId, slug) =>
        {
            var q = ctx.Request.Query;
            if (!ScimFilterParser.TryParse(q["filter"].ToString(), out var filter)) throw new ScimRequestException(400, "invalidFilter", "Only userName eq \"x\" and externalId eq \"x\" filters are supported.");
            var start = ReadInt(q["startIndex"].ToString(), ScimProtocol.DefaultStartIndex);
            var count = ReadInt(q["count"].ToString(), ScimProtocol.DefaultCount);
            var page = await sender.Send(new ScimListUsersQuery(orgId, filter, start, count), ctx.RequestAborted);
            return Json(StatusCodes.Status200OK, ScimUserJson.List(page, id => LocationOf(ctx, slug, id)));
        }));

        g.MapGet("/Users/{id}", (string id, HttpContext ctx, ISender sender) => RunAsync(ctx, write: false, async (orgId, slug) =>
        {
            var user = await sender.Send(new ScimGetUserQuery(orgId, ParseId(id)), ctx.RequestAborted);
            return Json(StatusCodes.Status200OK, ScimUserJson.Write(user, LocationOf(ctx, slug, user.Id)));
        }));

        g.MapPut("/Users/{id}", (string id, HttpContext ctx, ISender sender) => RunAsync(ctx, write: true, async (orgId, slug) =>
        {
            var guid = ParseId(id);
            var root = await ReadBodyAsync(ctx);
            if (!ScimUserJson.TryReadUser(root, out var write, out var error)) throw ScimRequestException.InvalidValue(error);
            var user = await sender.Send(new ScimUpdateUserCommand(orgId, slug, guid, write, null), ctx.RequestAborted);
            return Json(StatusCodes.Status200OK, ScimUserJson.Write(user, LocationOf(ctx, slug, user.Id)));
        }));

        g.MapPatch("/Users/{id}", (string id, HttpContext ctx, ISender sender) => RunAsync(ctx, write: true, async (orgId, slug) =>
        {
            var guid = ParseId(id);
            var root = await ReadBodyAsync(ctx);
            if (!ScimUserJson.TryReadPatch(root, out var ops, out var error)) throw ScimRequestException.InvalidValue(error);
            var user = await sender.Send(new ScimUpdateUserCommand(orgId, slug, guid, null, ops), ctx.RequestAborted);
            return Json(StatusCodes.Status200OK, ScimUserJson.Write(user, LocationOf(ctx, slug, user.Id)));
        }));

        g.MapDelete("/Users/{id}", (string id, HttpContext ctx, ISender sender) => RunAsync(ctx, write: true, async (orgId, slug) =>
        {
            await sender.Send(new ScimDeleteUserCommand(orgId, slug, ParseId(id)), ctx.RequestAborted);
            return Results.NoContent();
        }));

        return endpoints;
    }

    // One wrapper for every route: SCIM error bodies, scim_sync_failed / scim_sync telemetry and the last-sync mark (D2, D7, D9).
    private static async Task<IResult> RunAsync(HttpContext ctx, bool write, Func<Guid, string, Task<IResult>> body)
    {
        var orgId = (Guid)ctx.Items[ScimBearerFilter.OrgIdKey]!;
        var slug = (string)ctx.Request.RouteValues["orgSlug"]!;
        var services = ctx.RequestServices;
        var telemetry = services.GetRequiredService<WaTelemetryReporter>();
        var ct = ctx.RequestAborted;
        var sw = Stopwatch.StartNew();
        IResult result;
        try
        {
            result = await body(orgId, slug);
        }
        catch (ScimRequestException ex)
        {
            if (ex.Status == StatusCodes.Status400BadRequest) telemetry.ScimSyncFailed(slug, "bad_body");
            await ScimErrorWriter.WriteAsync(ctx.Response, ex.Status, ex.ScimType, ex.Message, ct);
            return Results.Empty;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // GlobalErrorMiddleware would write Problem+JSON, which SCIM clients cannot read; the log line carries the type, not the message (TA-9.4).
            LogScimFailure(services.GetRequiredService<ILoggerFactory>().CreateLogger("wa.api.ScimEndpoints"), ex.GetType().ToString());
            telemetry.ScimSyncFailed(slug, "upstream");
            await ScimErrorWriter.WriteAsync(ctx.Response, StatusCodes.Status500InternalServerError, "Internal server error.", ct);
            return Results.Empty;
        }

        sw.Stop();
        if (write) telemetry.ScimSync(slug, sw.ElapsedMilliseconds);
        await MarkSyncedAsync(services, orgId, ct);
        return result;
    }

    // D9: every 2xx answer counts as a sync. Best effort; a failed mark must not fail the request.
    private static async Task MarkSyncedAsync(IServiceProvider services, Guid orgId, CancellationToken ct)
    {
        try
        {
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            await services.GetRequiredService<IScimSecretStore>().MarkSyncedAsync(orgId, now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogMarkSyncedFailed(services.GetRequiredService<ILoggerFactory>().CreateLogger("wa.api.ScimEndpoints"), ex.GetType().ToString());
        }
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpContext ctx)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new ScimRequestException(400, "invalidSyntax", "The request body is not valid JSON.");
        }
    }

    private static Guid ParseId(string id) => Guid.TryParse(id, out var guid) ? guid : throw ScimRequestException.NotFound();

    private static int ReadInt(string text, int fallback)
    {
        if (text.Length == 0) return fallback;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw ScimRequestException.InvalidValue("startIndex and count must be whole numbers.");
    }

    private static string LocationOf(HttpContext ctx, string slug, Guid id)
    {
        var configured = ctx.RequestServices.GetRequiredService<IConfiguration>()["Wa:Url:Api"]?.TrimEnd('/');
        var baseUrl = string.IsNullOrEmpty(configured) ? $"{ctx.Request.Scheme}://{ctx.Request.Host}" : configured;
        return $"{baseUrl}/scim/{slug}/Users/{id:D}";
    }

    private static IResult Json(int status, object body) => Results.Json(body, contentType: ScimErrorWriter.ContentType, statusCode: status);

    [LoggerMessage(Level = LogLevel.Error, Message = "SCIM request failed with {ExceptionType}")]
    private static partial void LogScimFailure(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SCIM last-sync mark failed with {ExceptionType}")]
    private static partial void LogMarkSyncedFailed(ILogger logger, string exceptionType);
}
