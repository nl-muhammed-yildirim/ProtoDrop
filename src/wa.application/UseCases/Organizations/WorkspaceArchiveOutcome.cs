namespace wa.application.UseCases.Organizations;

/// <summary>Result kind of archiving a workspace (US-043-03).</summary>
public enum WorkspaceArchiveOutcome
{
    /// <summary>The workspace was archived now.</summary>
    Archived,

    /// <summary>The workspace was already archived; nothing changed.</summary>
    AlreadyArchived,

    /// <summary>No such workspace in the organization.</summary>
    NotFound,

    /// <summary>The workspace is General, which cannot be archived (EC-043-6).</summary>
    General
}
