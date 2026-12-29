namespace wa.application.UseCases.Organizations;

/// <summary>Result kind of moving a member into a workspace (US-043-03).</summary>
public enum WorkspaceAssignOutcome
{
    /// <summary>The member was moved and the change was audited.</summary>
    Assigned,

    /// <summary>The member already had this workspace; nothing changed.</summary>
    Unchanged,

    /// <summary>No such workspace in the organization.</summary>
    WorkspaceNotFound,

    /// <summary>The workspace is archived.</summary>
    WorkspaceArchived,

    /// <summary>The target is not an active member of the organization.</summary>
    MemberNotFound
}
