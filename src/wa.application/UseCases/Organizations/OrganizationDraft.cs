using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>Everything one create writes in a single transaction (FR-040-5). The audit row's <see cref="OrgAuditEntry.AtUtc"/> is set by the database clock (EC-040-6).</summary>
/// <param name="Organization">The organization.</param>
/// <param name="GeneralWorkspace">Its General workspace.</param>
/// <param name="Admin">The creator's membership (OrgAdmin).</param>
/// <param name="Created">The org.created audit row.</param>
public sealed record OrganizationDraft(Organization Organization, Workspace GeneralWorkspace, OrgMember Admin, OrgAuditEntry Created);

/// <summary>Outcome of <see cref="IOrganizationStore.CreateAsync"/>.</summary>
public enum OrgCreateOutcome
{
    /// <summary>Everything was written.</summary>
    Created,
    /// <summary>The slug is already used; nothing was written.</summary>
    SlugTaken,
    /// <summary>The user already has an active membership; nothing was written.</summary>
    AlreadyInOrg,
    /// <summary>The user is missing or soft-deleted; nothing was written.</summary>
    UserNotFound
}
