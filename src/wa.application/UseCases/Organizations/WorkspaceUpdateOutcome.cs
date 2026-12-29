namespace wa.application.UseCases.Organizations;

/// <summary>US-043-02: how a workspace update ended.</summary>
public enum WorkspaceUpdateOutcome
{
    /// <summary>At least one field changed and the audit row was written.</summary>
    Updated,

    /// <summary>No field differs from the stored state; nothing was written.</summary>
    Unchanged,

    /// <summary>The workspace does not exist in the organization.</summary>
    NotFound,

    /// <summary>The General workspace cannot take another name (EC-043-6).</summary>
    GeneralRename,

    /// <summary>Another workspace of the organization already has the name.</summary>
    NameTaken,

    /// <summary>No plan has the given code.</summary>
    PlanNotFound
}
