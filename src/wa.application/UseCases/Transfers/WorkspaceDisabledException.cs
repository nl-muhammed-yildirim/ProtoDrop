namespace wa.application.UseCases.Transfers;

/// <summary>Thrown when a workspace limit override is 0, so new sends from that workspace are off (US-043-02, EC-043-5).</summary>
public sealed class WorkspaceDisabledException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="WorkspaceDisabledException"/> class.</summary>
    internal WorkspaceDisabledException()
        : base("Sends from this workspace are turned off by your organization admin.")
    {
    }
}
