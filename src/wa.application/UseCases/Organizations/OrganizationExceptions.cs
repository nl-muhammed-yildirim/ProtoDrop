using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-01 (D-07, D6): the plan is not Business, or the user already belongs to an organization. The endpoint maps it to 403 FORBIDDEN.</summary>
public sealed class OrganizationForbiddenException : Exception
{
    private OrganizationForbiddenException(string message) : base(message) { }

    /// <summary>The caller's plan is not Business.</summary>
    /// <returns>A new exception.</returns>
    public static OrganizationForbiddenException ForPlan() => new("Organizations require the Business plan.");

    /// <summary>The caller already has an active membership.</summary>
    /// <returns>A new exception.</returns>
    public static OrganizationForbiddenException ForAlreadyMember() => new("You already belong to an organization.");

    /// <summary>The caller is an active member but not an OrgAdmin (US-040-02).</summary>
    /// <returns>A new exception.</returns>
    public static OrganizationForbiddenException ForNotAdmin() => new("Only an organization admin can do this.");

    /// <summary>The signed-in address is not the one the invite was sent to (US-040-02).</summary>
    /// <returns>A new exception.</returns>
    public static OrganizationForbiddenException ForEmailMismatch() => new("This invite was sent to a different email address.");
}

/// <summary>An organization field failed validation; the endpoint maps it to 400 VALIDATION with <see cref="Field"/> as the error field.</summary>
public sealed class OrganizationValidationException : Exception
{
    private OrganizationValidationException(string field, string message) : base(message) => Field = field;

    /// <summary>The request field that failed: <c>name</c>, <c>slug</c> or <c>region</c>.</summary>
    public string Field { get; }

    /// <summary>The name is empty after normalization.</summary>
    /// <returns>A new exception for the <c>name</c> field.</returns>
    public static OrganizationValidationException ForNameRequired() => new("name", "Name is required.");

    /// <summary>The name is longer than <see cref="Organization.NameMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>name</c> field.</returns>
    public static OrganizationValidationException ForNameTooLong() => new("name", $"Name must be at most {Organization.NameMaxLength} characters.");

    /// <summary>The workspace name is longer than <see cref="Workspace.NameMaxLength"/> (US-043-01).</summary>
    /// <returns>A new exception for the <c>name</c> field.</returns>
    public static OrganizationValidationException ForWorkspaceNameTooLong() => new("name", $"Name must be at most {Workspace.NameMaxLength} characters.");

    /// <summary>The workspace description is longer than <see cref="Workspace.DescriptionMaxLength"/> (US-043-01).</summary>
    /// <returns>A new exception for the <c>description</c> field.</returns>
    public static OrganizationValidationException ForWorkspaceDescriptionTooLong() =>
        new("description", $"Description must be at most {Workspace.DescriptionMaxLength} characters.");

    /// <summary>The slug is missing or breaks the slug rule.</summary>
    /// <returns>A new exception for the <c>slug</c> field.</returns>
    public static OrganizationValidationException ForSlugInvalid() =>
        new("slug", $"Choose a slug of {Organization.SlugMinLength} to {Organization.SlugMaxLength} characters: letters a-z, digits and hyphens.");

    /// <summary>The region is not the EU value (D-41).</summary>
    /// <returns>A new exception for the <c>region</c> field.</returns>
    public static OrganizationValidationException ForRegionInvalid() => new("region", "Only the European Union region is available.");

    /// <summary>The invite list is empty, or an address is not valid (US-040-02).</summary>
    /// <returns>A new exception for the <c>emails</c> field.</returns>
    public static OrganizationValidationException ForEmailsInvalid() => new("emails", "Enter one or more valid email addresses.");

    /// <summary>The invite list is longer than the plan allows (US-040-02).</summary>
    /// <param name="max">The plan's MAX_EMAILS.</param>
    /// <returns>A new exception for the <c>emails</c> field.</returns>
    public static OrganizationValidationException ForTooManyEmails(int max) => new("emails", $"You can invite at most {max} addresses at once.");

    /// <summary>The role is not <c>member</c> or <c>orgAdmin</c> (US-040-02).</summary>
    /// <returns>A new exception for the <c>role</c> field.</returns>
    public static OrganizationValidationException ForRoleInvalid() => new("role", "Role must be member or orgAdmin.");

    /// <summary>The invite token is missing or malformed (US-040-02).</summary>
    /// <returns>A new exception for the <c>token</c> field.</returns>
    public static OrganizationValidationException ForTokenInvalid() => new("token", "The invite token is not valid.");

    /// <summary>An audit filter (<c>actor</c>, <c>action</c>, <c>entityType</c>, <c>from</c>, <c>to</c>) is not valid (US-040-03).</summary>
    /// <param name="field">The request field that failed.</param>
    /// <returns>A new exception for <paramref name="field"/>.</returns>
    public static OrganizationValidationException ForAuditFilter(string field) => new(field, $"The {field} filter is not valid.");

    /// <summary>The General workspace cannot be archived (EC-043-6).</summary>
    /// <returns>A new exception for the <c>workspaceId</c> field.</returns>
    public static OrganizationValidationException ForGeneralWorkspaceArchive() => new("workspaceId", "The General workspace cannot be archived.");

    /// <summary>A member cannot be moved into an archived workspace (US-043-03).</summary>
    /// <returns>A new exception for the <c>workspaceId</c> field.</returns>
    public static OrganizationValidationException ForWorkspaceArchived() => new("workspaceId", "This workspace is archived. Choose an active workspace.");

    /// <summary>The General workspace keeps its name (EC-043-6).</summary>
    /// <returns>A new exception for the <c>name</c> field.</returns>
    public static OrganizationValidationException ForGeneralWorkspaceRename() => new("name", "The General workspace cannot be renamed.");

    /// <summary>The plan code is blank or does not name an existing plan (US-043-02).</summary>
    /// <returns>A new exception for the <c>plan</c> field.</returns>
    public static OrganizationValidationException ForPlanInvalid() => new("plan", "Choose an existing plan.");

    /// <summary>The limit overrides were rejected by the parser (US-043-02, FR-043-1).</summary>
    /// <param name="error">Error text from the parser; names a key, never a value.</param>
    /// <returns>A new exception for the <c>limitsOverrides</c> field.</returns>
    public static OrganizationValidationException ForLimitsOverrides(string error) => new("limitsOverrides", error);

    /// <summary>The provider in the route is not Microsoft Entra ID (US-038-01; SAML is US-038-03).</summary>
    /// <returns>A new exception for the <c>provider</c> field.</returns>
    public static OrganizationValidationException ForIdpProviderUnsupported() => new("provider", "Only Microsoft Entra ID can be connected here.");

    /// <summary>The scope of a SCIM secret revoke is not empty or <c>previous</c> (US-039-03).</summary>
    /// <returns>A new exception for the <c>scope</c> field.</returns>
    public static OrganizationValidationException ForScimScopeInvalid() => new("scope", "Use no scope, or scope=previous.");

    /// <summary>The tenant id is not a GUID or a domain name (US-038-01).</summary>
    /// <returns>A new exception for the <c>tenantId</c> field.</returns>
    public static OrganizationValidationException ForTenantIdInvalid() => new("tenantId", "Enter the Directory (tenant) ID as a GUID or your organization's domain.");

    /// <summary>The client id is not a GUID (US-038-01).</summary>
    /// <returns>A new exception for the <c>clientId</c> field.</returns>
    public static OrganizationValidationException ForClientIdInvalid() => new("clientId", "Enter the Application (client) ID as a GUID.");

    /// <summary>The enforcement flag came together with an identifier (US-038-04).</summary>
    /// <returns>A new exception for the <c>enforced</c> field.</returns>
    public static OrganizationValidationException ForEnforcedAlone() => new("enforced", "Change enforcement on its own.");

    /// <summary>The required group came together with another field (US-038-05).</summary>
    /// <returns>A new exception for the <c>requiredGroup</c> field.</returns>
    public static OrganizationValidationException ForRequiredGroupAlone() => new("requiredGroup", "Change the group on its own.");

    /// <summary>The required group is too long or holds characters the column cannot keep (US-038-05).</summary>
    /// <returns>A new exception for the <c>requiredGroup</c> field.</returns>
    public static OrganizationValidationException ForRequiredGroupInvalid() => new("requiredGroup", "Use up to 128 plain characters, or paste the group's object ID.");

    /// <summary>No member has signed in with the organization account yet, so enforcement cannot be turned on (US-038-04).</summary>
    /// <returns>A new exception for the <c>enforced</c> field.</returns>
    public static OrganizationValidationException ForEnforceNeedsLinkedMember() => new("enforced", "Sign in once with your organization account before you require it.");
}

/// <summary>EC-040-5: the slug is taken. The endpoint maps it to 409 ORG_SLUG_TAKEN with the suggestions as errors[] items.</summary>
public sealed class OrgSlugTakenException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgSlugTakenException"/> class.</summary>
    /// <param name="suggestions">Free slugs to offer instead; may be empty.</param>
    public OrgSlugTakenException(IReadOnlyList<string> suggestions) : base("That slug is taken.") => Suggestions = suggestions;

    /// <summary>Free slugs to offer instead.</summary>
    public IReadOnlyList<string> Suggestions { get; }
}

/// <summary>The session user no longer exists or was deleted; the endpoint maps it to 401 UNAUTHENTICATED.</summary>
public sealed class OrganizationUserMissingException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrganizationUserMissingException"/> class.</summary>
    public OrganizationUserMissingException() : base("The user does not exist.") { }
}

/// <summary>US-040-02: an admin invited their own address. The endpoint maps it to 400 SELF_INVITE.</summary>
public sealed class OrgSelfInviteException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgSelfInviteException"/> class.</summary>
    public OrgSelfInviteException() : base("You cannot invite yourself.") { }
}

/// <summary>US-040-02: the invite was already accepted by this user. The endpoint maps it to 409 INVITE_REDEEMED.</summary>
public sealed class OrgInviteRedeemedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgInviteRedeemedException"/> class.</summary>
    public OrgInviteRedeemedException() : base("This invite was already used.") { }
}

/// <summary>US-040-02 (EC-040-2): the change would leave no active OrgAdmin. The endpoint maps it to 409 ORG_LAST_ADMIN.</summary>
public sealed class OrgLastAdminException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgLastAdminException"/> class.</summary>
    public OrgLastAdminException() : base("Make someone else an admin first.") { }
}

/// <summary>US-040-02: the caller is not an active member of the organization, or the target member is not active. The endpoint maps it to 404 NOT_FOUND.</summary>
public sealed class OrgNotFoundException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgNotFoundException"/> class.</summary>
    public OrgNotFoundException() : base("Not found.") { }
}

/// <summary>US-040-03 (FR-040-7): the audit export would hold more rows than <see cref="OrgAuditEntry.ExportMaxRows"/>. The endpoint maps it to 406 AUDIT_EXPORT_TOO_LARGE.</summary>
public sealed class OrgAuditExportTooLargeException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgAuditExportTooLargeException"/> class.</summary>
    /// <param name="rows">Number of rows the filter matches.</param>
    public OrgAuditExportTooLargeException(long rows)
        : base($"The export has {rows} rows; the limit is {OrgAuditEntry.ExportMaxRows}. Narrow the date range.") => Rows = rows;

    /// <summary>Number of rows the filter matches.</summary>
    public long Rows { get; }
}
