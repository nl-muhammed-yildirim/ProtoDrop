using System.Text.Json;
using MediatR;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.domain;
using wa.domain.Collections;
using wa.domain.Correlation;
using wa.domain.Organizations;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Organizations;

/// <summary>
/// US-040-01 (FR-040-1, FR-040-5): creates an organization. Order: plan gate, name / slug / region validation, Business plan lookup, one transaction in the store,
/// <c>org.created</c> event, <c>org_created</c> telemetry. The plan gate runs before validation so a non-Business user never sees field errors.
/// </summary>
/// <param name="store">Persistence port for organizations.</param>
/// <param name="plans">Reads the seeded Business plan row.</param>
/// <param name="plan">Plan context of the current request.</param>
/// <param name="events">Publishes the <c>org.created</c> event.</param>
/// <param name="telemetry">Closed-set telemetry exit.</param>
/// <param name="time">Clock source.</param>
public sealed class CreateOrganizationHandler(IOrganizationStore store, IPlansStore plans, IPlanContextAccessor plan, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)
    : IRequestHandler<CreateOrganizationCommand, CreateOrganizationResult>
{
    private readonly IOrganizationStore _store = store;
    private readonly IPlansStore _plans = plans;
    private readonly IPlanContextAccessor _plan = plan;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="OrganizationForbiddenException">The plan is not Business, or the user already belongs to an organization.</exception>
    /// <exception cref="OrganizationValidationException">The name, slug or region is invalid.</exception>
    /// <exception cref="OrgSlugTakenException">The slug is used by another organization.</exception>
    /// <exception cref="OrganizationUserMissingException">The user no longer exists.</exception>
    public async Task<CreateOrganizationResult> Handle(CreateOrganizationCommand request, CancellationToken cancellationToken)
    {
        if (!string.Equals((await _plan.GetAsync(cancellationToken)).PlanCode, Plan.BusinessCode, StringComparison.Ordinal))
            throw OrganizationForbiddenException.ForPlan();

        var name = CollectionText.NormalizeTitle(request.Name);
        if (name.Length == 0) throw OrganizationValidationException.ForNameRequired();
        if (name.Length > Organization.NameMaxLength) throw OrganizationValidationException.ForNameTooLong();

        var slug = string.IsNullOrWhiteSpace(request.Slug) ? OrgSlug.FromName(name) : OrgSlug.Normalize(request.Slug);
        if (!OrgSlug.IsValid(slug)) throw OrganizationValidationException.ForSlugInvalid();

        var region = string.IsNullOrWhiteSpace(request.Region) ? Organization.DefaultRegion : request.Region.Trim();
        if (!string.Equals(region, Organization.DefaultRegion, StringComparison.Ordinal))
            throw OrganizationValidationException.ForRegionInvalid();

        var business = await _plans.GetAsync(Plan.BusinessCode, cancellationToken);
        var now = _time.GetUtcNow().UtcDateTime;
        var orgId = Guid.NewGuid();
        var workspaceId = Guid.NewGuid();
        var draft = new OrganizationDraft(
            new Organization { Id = orgId, Slug = slug, Name = name, PlanId = business.Id, Region = region, CreatedAtUtc = now },
            new Workspace { Id = workspaceId, OrganizationId = orgId, Name = Workspace.GeneralName, PlanId = business.Id, Status = Workspace.ActiveStatus, CreatedAtUtc = now },
            new OrgMember { OrganizationId = orgId, AppUserId = request.AppUserId, Role = OrgMemberRole.OrgAdmin, JoinedAtUtc = now },
            new OrgAuditEntry
            {
                OrganizationId = orgId,
                ActorAppUserId = request.AppUserId,
                Action = OrgAuditEntry.OrgCreatedAction,
                EntityType = OrgAuditEntry.OrganizationEntityType,
                EntityId = orgId,
                IpHash = string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp),
                AtUtc = now, // replaced by the database clock on insert (EC-040-6)
                DetailsJson = JsonSerializer.Serialize(new { slug, region })
            });

        switch (await _store.CreateAsync(draft, cancellationToken))
        {
            case OrgCreateOutcome.SlugTaken:
                var candidates = OrgSlug.Candidates(slug);
                var taken = await _store.TakenSlugsAsync(candidates, cancellationToken);
                throw new OrgSlugTakenException(candidates.Where(c => !taken.Contains(c)).Take(3).ToList());
            case OrgCreateOutcome.AlreadyInOrg:
                throw OrganizationForbiddenException.ForAlreadyMember();
            case OrgCreateOutcome.UserNotFound:
                throw new OrganizationUserMissingException();
        }

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.OrgCreated,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = GetCorrelationGuid(),
            PartitionKey = orgId.ToString("n"),
            Payload = new { orgId, slug, region }
        }, cancellationToken);

        _telemetry.LogEvent(TelemetryEvents.OrgCreated);

        return new CreateOrganizationResult(orgId, slug, name, region, business.Code, OrgMemberRole.WireName(OrgMemberRole.OrgAdmin), workspaceId, now);
    }

    /// <summary>Derives the correlation Guid from the W3C trace-id; falls back to a fresh Guid outside a request (same as CreateCollectionHandler).</summary>
    private static Guid GetCorrelationGuid()
    {
        var traceId = CorrelationContext.CurrentRequest?.TraceId;
        if (traceId is not null && traceId.Length == 32)
        {
            var hex = traceId.Replace("-", "");
            if (hex.Length == 32 && hex.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return new Guid(hex);
        }
        return Guid.NewGuid();
    }
}
