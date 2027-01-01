using System.Text.Json.Serialization;

namespace wa.domain;

/// <summary>
/// TA-5.3 closed event-type list — no ad-hoc types at M0. Serialized names are the wire contract (TA-5.2).
/// 12 members at M0 — the 12th (MagicLinkRequested) added for T-008-04 (D-6: EC-008-3 + TA-9.1 single-use token).
/// The 13th (BillingEmailRequested) added for US-019-04 (FR-019-7: billing emails flow through f-email).
/// The 14th (CollectionCreated) added for US-025-01 (F-COL-001).
/// The 15th (CollectionEntryCreated) added for US-026-01 (F-COL-002).
/// The 16th (CollectionEntryStatusChanged) added for US-027-03 (F-COL-003).
/// The 17th (CollectionStatusChanged) added for US-028-01 (F-COL-004).
/// The 18th (AlbumCreated) added for US-034-01 (F-ALB-001).
/// The 19th–20th (AlbumContributorInvited, AlbumItemAdded) for US-036-01; the 21st (AlbumStatusChanged) for US-036-04.
/// The 23rd (DocumentCreated) added for US-030-01 (F-SGN-001).
/// The 24th (DocumentSigned) added for US-030-02 (F-SGN-001; published by F-SGN-002).
/// </summary>
[JsonConverter(typeof(EventTypeConverter))]
public enum EventType
{
    /// <summary>A sender finalized a transfer; the wire name is <c>transfer.created</c>.</summary>
    [JsonPropertyName("transfer.created")]
    TransferCreated,

    /// <summary>A transfer passed its expiry time; the wire name is <c>transfer.expired</c>.</summary>
    [JsonPropertyName("transfer.expired")]
    TransferExpired,

    /// <summary>A transfer was deleted by its owner or by cleanup; the wire name is <c>transfer.deleted</c>.</summary>
    [JsonPropertyName("transfer.deleted")]
    TransferDeleted,

    /// <summary>A notification email was handed to the mail provider; the wire name is <c>email.sent</c>.</summary>
    [JsonPropertyName("email.sent")]
    EmailSent,

    /// <summary>Sending a notification email failed permanently; the wire name is <c>email.failed</c>.</summary>
    [JsonPropertyName("email.failed")]
    EmailFailed,

    /// <summary>A recipient finished downloading a file or the zip; the wire name is <c>download.completed</c>.</summary>
    [JsonPropertyName("download.completed")]
    DownloadCompleted,

    /// <summary>The zip of a multi-file transfer was built; the wire name is <c>zip.generated</c>.</summary>
    [JsonPropertyName("zip.generated")]
    ZipGenerated,

    /// <summary>A new account was created; the wire name is <c>user.created</c>.</summary>
    [JsonPropertyName("user.created")]
    UserCreated,

    /// <summary>An account was deleted (GDPR erasure starts); the wire name is <c>account.deleted</c>.</summary>
    [JsonPropertyName("account.deleted")]
    AccountDeleted,

    /// <summary>A user's plan changed through billing or admin action; the wire name is <c>plan.changed</c>.</summary>
    [JsonPropertyName("plan.changed")]
    PlanChanged,

    /// <summary>An administrator performed an audited action; the wire name is <c>admin.action</c>.</summary>
    [JsonPropertyName("admin.action")]
    AdminAction,

    /// <summary>
    /// T-008-04 (TA-9.1): magic-link request — f-email worker sends the sign-in link. 12th member at M0 (D-6).
    /// </summary>
    [JsonPropertyName("auth.magic_link_requested")]
    MagicLinkRequested,

    /// <summary>
    /// US-019-04 (FR-019-7, D-3): billing email request — f-email worker sends billing_* emails. 13th member.
    /// </summary>
    [JsonPropertyName("billing.email_requested")]
    BillingEmailRequested,

    /// <summary>
    /// US-025-01 (F-COL-001): a collection was created; the wire name is <c>collection.created</c>. 14th member.
    /// </summary>
    [JsonPropertyName("collection.created")]
    CollectionCreated,

    /// <summary>
    /// US-026-01 (F-COL-002): a contributor submitted files to a collection; the wire name is <c>collection.entry.created</c>. 15th member.
    /// </summary>
    [JsonPropertyName("collection.entry.created")]
    CollectionEntryCreated,

    /// <summary>
    /// US-027-03 (F-COL-003): the owner changed a submission's status; the wire name is <c>collection.entry.status_changed</c>. 16th member.
    /// </summary>
    [JsonPropertyName("collection.entry.status_changed")]
    CollectionEntryStatusChanged,

    /// <summary>
    /// US-028-01 (F-COL-004): a collection's status changed (Open→PastDue by the timer; later PastDue→Closed and re-open); the wire name is <c>collection.status_changed</c>. 17th member.
    /// </summary>
    [JsonPropertyName("collection.status_changed")]
    CollectionStatusChanged,

    /// <summary>
    /// US-034-01 (F-ALB-001): an owner created a shared album; the wire name is <c>album.created</c>. 18th member.
    /// </summary>
    [JsonPropertyName("album.created")]
    AlbumCreated,

    /// <summary>
    /// US-036-01 (F-ALB-003): an owner invited someone to add to an album; the wire name is <c>album.contributor_invited</c>. 19th member.
    /// </summary>
    [JsonPropertyName("album.contributor_invited")]
    AlbumContributorInvited,

    /// <summary>
    /// US-036-01 (F-ALB-003): a file was added to an album; the wire name is <c>album.item_added</c>. 20th member.
    /// </summary>
    [JsonPropertyName("album.item_added")]
    AlbumItemAdded,

    /// <summary>
    /// US-036-04 (F-ALB-003, FR-036-6): an owner closed or re-opened an album; the wire name is <c>album.status_changed</c>. 21st member.
    /// </summary>
    [JsonPropertyName("album.status_changed")]
    AlbumStatusChanged,

    /// <summary>
    /// US-035-01 (F-ALB-002): an owner invited people to an album by email; the wire name is <c>album.invited</c>. 22nd (AlbumInvited) for US-035-01.
    /// </summary>
    [JsonPropertyName("album.invited")]
    AlbumInvited,

    /// <summary>
    /// US-030-01 (F-SGN-001): an owner sent a document for signature; the wire name is <c>document.created</c>. 23rd member.
    /// </summary>
    [JsonPropertyName("document.created")]
    DocumentCreated,

    /// <summary>
    /// US-030-02 (F-SGN-001) consumer, F-SGN-002 publisher: a signer signed; payload { documentId, recipientId }. 24th member.
    /// </summary>
    [JsonPropertyName("document.signed")]
    DocumentSigned,

    /// <summary>
    /// US-030-04 (F-SGN-001): the owner voided a document; payload { documentId }. 25th member.
    /// </summary>
    [JsonPropertyName("document.voided")]
    DocumentVoided,

    /// <summary>
    /// US-033-01 (F-SGN-004): the final PDF was generated; payload { documentId, finalBlobPath }. 26th member.
    /// </summary>
    [JsonPropertyName("document.completed")]
    DocumentCompleted,

    /// <summary>
    /// US-033-01 (F-SGN-004, EC-033-1): the final PDF could not be generated; payload { documentId, reason }. 27th member.
    /// </summary>
    [JsonPropertyName("document.final_failed")]
    DocumentFinalFailed,

    /// <summary>
    /// US-040-01 (F-ENT-003): an organization was created; payload { orgId, slug, region }. 28th member.
    /// </summary>
    [JsonPropertyName("org.created")]
    OrgCreated,

    /// <summary>
    /// US-040-02 (F-ENT-003): an organization invite was issued; payload { orgId, inviteId, token }. 29th member.
    /// </summary>
    [JsonPropertyName("org.member.invited")]
    OrgMemberInvited,

    /// <summary>US-038-02 (F-ENT-001): a member signed in through SSO; payload { orgSlug, userId, provider, jti }. 30th member.</summary>
    [JsonPropertyName("sso.login")]
    SsoLogin,

    /// <summary>US-039-01 (F-ENT-002): a SCIM user resource changed; payload { orgId, userId, action }. 31st member.</summary>
    [JsonPropertyName("scim.user_synced")]
    ScimUserSynced,

    /// <summary>US-039-02 (F-ENT-002): a SCIM group was created or deleted, or its member set changed; payload { orgId, groupId }. 32nd member.</summary>
    [JsonPropertyName("scim.group_synced")]
    ScimGroupSynced
}
