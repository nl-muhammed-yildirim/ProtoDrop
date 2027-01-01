using System.Text.Json;
using wa.domain;

namespace wa.domain.unit.Events;

/// <summary>
/// T-054-06 group 1 (AC-054-2): the TA-5.2 envelope shape pinned byte-exact for EVERY type in the closed TA-5.3 list —
/// exactly the seven fields, nothing else; anything else fails CI. Plain <c>JsonSerializer</c>, no options: key names are
/// pinned by [JsonPropertyName] and EventType's bound converter emits its TA-5.3 wire name (the dotted form no naming policy produces).
/// </summary>
public class EnvelopeShapeTests
{
    private const string EventId = "11111111-2222-3333-4444-555555555555";
    private const string CorrelationId = "66666666-7777-8888-9999-000000000000";
    private const string OccurredAt = "2026-10-12T08:30:00Z";
    private const string PartitionKey = "transfer:22222222";

    // ---- AC-054-2: exact full-string equality for every TA-5.3 type — all 11 members of the closed list, one pass each ----

    [Fact]
    public void EventEnvelope_SerializesToExactTa52Shape_ForEveryTa53Type()
    {
        var ta53Types = new (EventType Type, string WireName)[]
        {
            (EventType.TransferCreated, "transfer.created"),
            (EventType.TransferExpired, "transfer.expired"),
            (EventType.TransferDeleted, "transfer.deleted"),
            (EventType.EmailSent, "email.sent"),
            (EventType.EmailFailed, "email.failed"),
            (EventType.DownloadCompleted, "download.completed"),
            (EventType.ZipGenerated, "zip.generated"),
            (EventType.UserCreated, "user.created"),
            (EventType.AccountDeleted, "account.deleted"),
            (EventType.PlanChanged, "plan.changed"),
            (EventType.AdminAction, "admin.action"),
            (EventType.MagicLinkRequested, "auth.magic_link_requested"),
            (EventType.BillingEmailRequested, "billing.email_requested"),
            (EventType.CollectionCreated, "collection.created"),
            (EventType.CollectionEntryCreated, "collection.entry.created"),
            (EventType.CollectionEntryStatusChanged, "collection.entry.status_changed"),
            (EventType.CollectionStatusChanged, "collection.status_changed"),
            (EventType.AlbumCreated, "album.created"),
            (EventType.AlbumContributorInvited, "album.contributor_invited"),
            (EventType.AlbumItemAdded, "album.item_added"),
            (EventType.AlbumStatusChanged, "album.status_changed"),
            (EventType.AlbumInvited, "album.invited"),
            (EventType.DocumentCreated, "document.created"),
            (EventType.DocumentSigned, "document.signed"),
            (EventType.DocumentVoided, "document.voided"),
            (EventType.DocumentCompleted, "document.completed"),
            (EventType.DocumentFinalFailed, "document.final_failed"),
            (EventType.OrgCreated, "org.created"),
            (EventType.OrgMemberInvited, "org.member.invited"),
            (EventType.SsoLogin, "sso.login"),
            (EventType.ScimUserSynced, "scim.user_synced"),
            (EventType.ScimGroupSynced, "scim.group_synced")
        };

        // The closed TA-5.3 list is exactly the 32 members of the closed list — 12th (MagicLinkRequested) added for T-008-04 (D-6), 13th (BillingEmailRequested) for US-019-04 (FR-019-7), 14th (CollectionCreated) for US-025-01, 15th (CollectionEntryCreated) for US-026-01, 16th (CollectionEntryStatusChanged) for US-027-03, 17th (CollectionStatusChanged) for US-028-01, 18th (AlbumCreated) for US-034-01, 19th (AlbumContributorInvited) and 20th (AlbumItemAdded) for US-036-01, 21st (AlbumStatusChanged) for US-036-04, 22nd (AlbumInvited) for US-035-01, 23rd (DocumentCreated) for US-030-01, 24th (DocumentSigned) for US-030-02, 25th (DocumentVoided) for US-030-04, 26th (DocumentCompleted) and 27th (DocumentFinalFailed) for US-033-01, 28th (OrgCreated) for US-040-01, 29th (OrgMemberInvited) for US-040-02, 30th (SsoLogin) for US-038-02, 31st (ScimUserSynced) for US-039-01, 32nd (ScimGroupSynced) for US-039-02.
        Assert.Equal(32, ta53Types.Length);
        Assert.Equal(ta53Types.Select(t => t.Type), Enum.GetValues<EventType>());

        foreach (var (type, wireName) in ta53Types)
            Assert.Equal(ExpectedEnvelope(wireName), JsonSerializer.Serialize(CreateEnvelope(type)));
    }

    // ---- AC-054-2: independent structural check — key sequence is exactly the seven fields, in order, nothing else ----

    [Fact]
    public void EventEnvelope_SerializedKeySequence_IsExactlyTheSevenTa52FieldsInOrder()
    {
        var actual = JsonSerializer.Serialize(CreateEnvelope(EventType.TransferCreated));

        using var doc = JsonDocument.Parse(actual);
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();

        Assert.Equal(
            new[] { "eventId", "eventType", "version", "occurredAt", "correlationId", "partitionKey", "payload" },
            keys);
    }

    private static string ExpectedEnvelope(string wireName) =>
        "{\"eventId\":\"" + EventId + "\",\"eventType\":\"" + wireName + "\",\"version\":1,\"occurredAt\":\"" + OccurredAt
        + "\",\"correlationId\":\"" + CorrelationId + "\",\"partitionKey\":\"" + PartitionKey
        + "\",\"payload\":{\"from\":\"a@b.com\",\"to\":\"c@d.com\"}}";

    private static EventEnvelope CreateEnvelope(EventType type) => new()
    {
        EventId = Guid.Parse(EventId),
        Type = type,
        Version = 1,
        OccurredAtUtc = new DateTime(2026, 10, 12, 8, 30, 0, DateTimeKind.Utc),
        CorrelationId = Guid.Parse(CorrelationId),
        PartitionKey = PartitionKey,
        Payload = new { from = "a@b.com", to = "c@d.com" }
    };
}
