using wa.domain.Privacy;

namespace wa.domain;

/// <summary>
/// One append-only audit row of an organization (FR-040-5). TA-3.2 addition: dbo.OrgAuditEntry. EF treats every column as read-only after
/// save; the API has no update or delete path. The create row is inserted in the same transaction as the organization.
/// </summary>
public class OrgAuditEntry
{
    /// <summary>Maximum length of <see cref="Action"/>.</summary>
    public const int ActionMaxLength = 64;

    /// <summary>Maximum length of <see cref="EntityType"/>.</summary>
    public const int EntityTypeMaxLength = 64;

    /// <summary>Maximum length of <see cref="ActorEmail"/>.</summary>
    public const int ActorEmailMaxLength = 320;

    /// <summary>Maximum length of <see cref="IpHash"/>.</summary>
    public const int HashMaxLength = 64;

    /// <summary>Action of the row written when an organization is created.</summary>
    public const string OrgCreatedAction = "org.created";

    /// <summary>Action of the row written when an OrgAdmin renames the organization (T-040-01-04).</summary>
    public const string OrgUpdatedAction = "org.updated";

    /// <summary>Entity type of an organization row.</summary>
    public const string OrganizationEntityType = "organization";

    /// <summary>Action of the row written when a member is invited (US-040-02).</summary>
    public const string MemberInvitedAction = "org.member.invited";

    /// <summary>Action of the row written when an invitee accepts (US-040-02).</summary>
    public const string MemberJoinedAction = "org.member.joined";

    /// <summary>Action of the row written when a member's role changes (US-040-02).</summary>
    public const string MemberRoleChangedAction = "org.member.role_changed";

    /// <summary>Action of the row written when a member is removed (US-040-02).</summary>
    public const string MemberRemovedAction = "org.member.removed";

    /// <summary>Entity type of an invite row; the entity id is the invite token id.</summary>
    public const string InviteEntityType = "org_invite";

    /// <summary>Entity type of a member row; the entity id is the user id.</summary>
    public const string MemberEntityType = "org_member";

    /// <summary>Action of the row written when an admin exports the audit log as CSV (US-040-03).</summary>
    public const string AuditExportedAction = "org.audit_exported";

    /// <summary>Action of the row written when an admin creates a workspace (US-043-01).</summary>
    public const string WorkspaceCreatedAction = "workspace.created";

    /// <summary>Action of the row written when an admin edits a workspace's name, plan or limit overrides (US-043-02).</summary>
    public const string WorkspaceUpdatedAction = "workspace.updated";

    /// <summary>Action of the row written when an admin archives a workspace (US-043-03).</summary>
    public const string WorkspaceArchivedAction = "workspace.archived";

    /// <summary>Action of the row written when an admin moves a member to another workspace (US-043-03).</summary>
    public const string WorkspaceMemberChangedAction = "workspace.member_changed";

    /// <summary>Entity type of a workspace row; the entity id is the workspace id.</summary>
    public const string WorkspaceEntityType = "workspace";

    /// <summary>Action of the row written when an admin connects, changes or removes the single sign-on configuration (US-038-01).</summary>
    public const string SsoConfigChangedAction = "sso.config_changed";

    /// <summary>Entity type of an identity-provider configuration row; the entity id is the IdpConfig id.</summary>
    public const string IdpConfigEntityType = "idp_config";

    /// <summary>Action of the row written when a member sign-in through the organization's IdP is refused because the person is outside the required group (US-038-05).</summary>
    public const string SsoLoginDeniedAction = "sso.login_denied";

    /// <summary>Entity type of a single sign-on event row; it has no entity id (US-038-05).</summary>
    public const string SsoEntityType = "sso";

    /// <summary>Action of the row written when an admin generates, rotates or revokes the SCIM secret (US-039-03). The details never hold the secret or its hash.</summary>
    public const string ScimSecretChangedAction = "scim.secret_changed";

    /// <summary>Action of the row written when a SCIM request changes a user resource (US-039-01).</summary>
    public const string ScimUserSyncedAction = "scim.user_synced";

    /// <summary>Entity type of a SCIM user resource row; the entity id is the SCIM resource id (US-039-01).</summary>
    public const string ScimUserEntityType = "scim_user";

    /// <summary>Action of the row written when a SCIM request changes a group resource (US-039-02).</summary>
    public const string ScimGroupSyncedAction = "scim.group_synced";

    /// <summary>Entity type of a SCIM group resource row; the entity id is the SCIM group id (US-039-02).</summary>
    public const string ScimGroupEntityType = "scim_group";

    /// <summary>Page size of the audit query (TA-4.1.4 pin).</summary>
    public const int PageSize = 25;

    /// <summary>Largest number of rows one CSV export may hold; one more is refused with 406 (FR-040-7).</summary>
    public const int ExportMaxRows = 10_000;

    /// <summary>Primary key (BIGINT IDENTITY).</summary>
    public long Id { get; set; }

    /// <summary>The organization.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>The acting user.</summary>
    public Guid? ActorAppUserId { get; set; }

    /// <summary>Copy of the actor's email; null when the actor is identified by id. PII (TA-9.4).</summary>
    [Pii]
    public string? ActorEmail { get; set; }

    /// <summary>Action name, for example <see cref="OrgCreatedAction"/>.</summary>
    public string Action { get; set; } = null!;

    /// <summary>Kind of entity the action touched.</summary>
    public string EntityType { get; set; } = null!;

    /// <summary>Id of the entity the action touched.</summary>
    public Guid? EntityId { get; set; }

    /// <summary>HMAC of the client IP; null when unknown.</summary>
    [NotPii("HMAC-SHA256 of the IP keyed by Wa:Jwt:Secret (TA-9.4) - never the raw IP")]
    public string? IpHash { get; set; }

    /// <summary>UTC instant of the action (database clock).</summary>
    public DateTime AtUtc { get; set; }

    /// <summary>JSON details of the action; may carry names. PII (TA-9.4).</summary>
    [Pii]
    public string? DetailsJson { get; set; }
}
