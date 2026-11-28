namespace wa.application.UseCases.Collections;

/// <summary>US-026-01: a contributor asked to start a submission to a collection its owner has closed. The endpoint maps it to 403 FORBIDDEN, keeping the closed code list intact.</summary>
public sealed class CollectionClosedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="CollectionClosedException"/> class.</summary>
    public CollectionClosedException() : base("This collection is closed.") { }
}
