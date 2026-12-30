namespace wa.application.UseCases.Organizations;

/// <summary>FR-041-3: the rename body carried a region. The endpoint maps it to 409 RESIDENCY_IMMUTABLE.</summary>
public sealed class OrgResidencyImmutableException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgResidencyImmutableException"/> class.</summary>
    public OrgResidencyImmutableException()
        : base("The region of an organization cannot be changed. Contact us about a migration.")
    {
    }
}
