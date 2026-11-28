namespace wa.application.UseCases.Collections;

/// <summary>US-025-01 (FR-025-4, D-23): the viewer's plan (or the global feature.collect gate) does not include Collect.
/// The endpoint maps it to 403 FORBIDDEN, keeping the closed code list intact.</summary>
public sealed class CollectionForbiddenException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="CollectionForbiddenException"/> class.</summary>
    public CollectionForbiddenException() : base("Collect requires Pro.") { }
}
