using System.Text.Json;
using wa.domain.Errors;
using wa.domain.Telemetry;

namespace wa.domain.unit.Organizations;

/// <summary>US-040-01: closed-set members and constants of the organization slice.</summary>
public class OrgClosedSetTests
{
    [Fact]
    public void OrgSlugTaken_Is409()
    {
        Assert.Equal("ORG_SLUG_TAKEN", ProblemCodes.OrgSlugTaken);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.OrgSlugTaken));
        Assert.Equal("Organization slug taken", ProblemCodes.TitleOf(ProblemCodes.OrgSlugTaken));
    }

    [Fact]
    public void OrgCreated_EventType_SerializesAsOrgCreated() =>
        Assert.Equal("\"org.created\"", JsonSerializer.Serialize(EventType.OrgCreated));

    [Fact]
    public void OrgCreated_Telemetry_Value() => Assert.Equal("org_created", TelemetryEvents.OrgCreated);

    [Theory]
    [InlineData("INVITE_REDEEMED", 409, "Invite already used")]
    [InlineData("SELF_INVITE", 400, "You cannot invite yourself")]
    [InlineData("ORG_LAST_ADMIN", 409, "Make someone else an admin first.")]
    public void MemberProblemCodes_StatusAndTitle(string code, int status, string title)
    {
        Assert.Equal(status, ProblemCodes.StatusOf(code));
        Assert.Equal(title, ProblemCodes.TitleOf(code));
    }

    [Fact]
    public void OrgMemberInvited_EventType_SerializesAsWireName() =>
        Assert.Equal("\"org.member.invited\"", JsonSerializer.Serialize(EventType.OrgMemberInvited));

    [Fact]
    public void OrgInviteExpired_Telemetry_Value() => Assert.Equal("org_invite_expired", TelemetryEvents.OrgInviteExpired);

    [Fact]
    public void AuditExportTooLarge_Is406()
    {
        Assert.Equal("AUDIT_EXPORT_TOO_LARGE", ProblemCodes.AuditExportTooLarge);
        Assert.Equal(406, ProblemCodes.StatusOf(ProblemCodes.AuditExportTooLarge));
        Assert.Equal("Audit export too large", ProblemCodes.TitleOf(ProblemCodes.AuditExportTooLarge));
    }

    [Fact]
    public void OrgAuditExport_Telemetry_Value() => Assert.Equal("org_audit_export", TelemetryEvents.OrgAuditExport);

    [Fact]
    public void AuditConstants_MatchSpec()
    {
        Assert.Equal("org.audit_exported", OrgAuditEntry.AuditExportedAction);
        Assert.Equal(25, OrgAuditEntry.PageSize);
        Assert.Equal(10_000, OrgAuditEntry.ExportMaxRows);
    }

    [Fact]
    public void WorkspaceNameTaken_Is409()
    {
        Assert.Equal("WORKSPACE_NAME_TAKEN", ProblemCodes.WorkspaceNameTaken);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.WorkspaceNameTaken));
        Assert.Equal("Workspace name taken", ProblemCodes.TitleOf(ProblemCodes.WorkspaceNameTaken));
    }

    [Fact]
    public void WorkspaceAuditConstants()
    {
        Assert.Equal("workspace.created", OrgAuditEntry.WorkspaceCreatedAction);
        Assert.Equal("workspace", OrgAuditEntry.WorkspaceEntityType);
        Assert.Equal("workspace.updated", OrgAuditEntry.WorkspaceUpdatedAction);
        Assert.Equal("workspace.archived", OrgAuditEntry.WorkspaceArchivedAction);
        Assert.Equal("workspace.member_changed", OrgAuditEntry.WorkspaceMemberChangedAction);
        Assert.Equal("scim.secret_changed", OrgAuditEntry.ScimSecretChangedAction); // US-039-03
        Assert.Equal(1, Workspace.ArchivedStatus);
    }

    [Fact]
    public void MemberAuditActions_AndInviteValidity()
    {
        Assert.Equal("org.member.invited", OrgAuditEntry.MemberInvitedAction);
        Assert.Equal("org.member.joined", OrgAuditEntry.MemberJoinedAction);
        Assert.Equal("org.member.role_changed", OrgAuditEntry.MemberRoleChangedAction);
        Assert.Equal("org.member.removed", OrgAuditEntry.MemberRemovedAction);
        Assert.Equal(7, OrgInvite.ValidityDays); // D-42
        Assert.Equal(4, AuthToken.OrgInvitePurpose);
    }

    [Theory]
    [InlineData("member", true, OrgMemberRole.Member)]
    [InlineData("orgAdmin", true, OrgMemberRole.OrgAdmin)]
    [InlineData("OrgAdmin", false, 0)]
    [InlineData("owner", false, 0)]
    [InlineData(null, false, 0)]
    public void Role_TryParse_IsExact(string? wire, bool ok, byte expected)
    {
        Assert.Equal(ok, OrgMemberRole.TryParse(wire, out var role));
        Assert.Equal(expected, role);
    }

    [Fact]
    public void WorkspaceDisabled_Is409() // US-043-02 (EC-043-5)
    {
        Assert.Equal("WORKSPACE_DISABLED", ProblemCodes.WorkspaceDisabled);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.WorkspaceDisabled));
        Assert.Equal("Workspace disabled", ProblemCodes.TitleOf(ProblemCodes.WorkspaceDisabled));
    }

    [Fact]
    public void ResidencyImmutable_Is409() // T-040-01-04 (FR-041-3)
    {
        Assert.Equal("RESIDENCY_IMMUTABLE", ProblemCodes.ResidencyImmutable);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.ResidencyImmutable));
        Assert.Equal("Region cannot be changed", ProblemCodes.TitleOf(ProblemCodes.ResidencyImmutable));
    }

    [Fact]
    public void OrgUpdatedAction_Value()
    {
        Assert.Equal("org.updated", OrgAuditEntry.OrgUpdatedAction);
    }

    [Fact]
    public void Constants_MatchD41()
    {
        Assert.Equal("westeurope", Organization.DefaultRegion);
        Assert.Equal(80, Organization.NameMaxLength);
        Assert.Equal(3, Organization.SlugMinLength);
        Assert.Equal(32, Organization.SlugMaxLength);
        Assert.Equal("General", Workspace.GeneralName);
        Assert.Equal(1, OrgMemberRole.OrgAdmin);
        Assert.Equal("orgAdmin", OrgMemberRole.WireName(OrgMemberRole.OrgAdmin));
        Assert.Equal("business", Plan.BusinessCode);
    }
}
