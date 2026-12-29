namespace wa.application.UseCases.Transfers;

/// <summary>Thrown when an org admin asks My Files for a workspace outside their organization (US-043-04); the endpoint maps it to 400 VALIDATION.</summary>
public sealed class MyFilesWorkspaceInvalidException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="MyFilesWorkspaceInvalidException"/> class.</summary>
    internal MyFilesWorkspaceInvalidException()
        : base("workspaceId is not a workspace of your organization.")
    {
    }
}
