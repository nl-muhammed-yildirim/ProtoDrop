namespace wa.application.UseCases.Collections;

/// <summary>D-37: the collection already holds <see cref="wa.domain.Collection.MaxEntries"/> entries. The endpoint maps it to 409 COLLECTION_FULL.</summary>
public sealed class CollectionFullException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="CollectionFullException"/> class.</summary>
    public CollectionFullException() : base("This collection is full.") { }
}
