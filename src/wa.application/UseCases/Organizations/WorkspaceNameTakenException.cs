namespace wa.application.UseCases.Organizations;

/// <summary>US-043-01 (EC-043-6): the organization already has this workspace name. The endpoint maps it to 409 WORKSPACE_NAME_TAKEN.</summary>
public sealed class WorkspaceNameTakenException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="WorkspaceNameTakenException"/> class.</summary>
    /// <param name="existingName">The stored name of the workspace that holds the name.</param>
    public WorkspaceNameTakenException(string existingName)
        : base($"A workspace named \"{existingName}\" already exists.") => ExistingName = existingName;

    /// <summary>The stored name of the workspace that holds the name.</summary>
    public string ExistingName { get; }
}
