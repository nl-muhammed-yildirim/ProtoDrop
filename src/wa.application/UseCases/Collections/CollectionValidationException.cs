using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>A collection field failed validation; the endpoint maps it to 400 VALIDATION with <see cref="Field"/> as the error field.</summary>
public sealed class CollectionValidationException : Exception
{
    private CollectionValidationException(string field, string message) : base(message) => Field = field;

    /// <summary>The request field that failed: <c>title</c> or <c>description</c>.</summary>
    public string Field { get; }

    /// <summary>The title is empty after normalization.</summary>
    /// <returns>A new exception for the <c>title</c> field.</returns>
    public static CollectionValidationException ForTitleRequired() => new("title", "Title is required.");

    /// <summary>The title is longer than <see cref="Collection.TitleMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>title</c> field.</returns>
    public static CollectionValidationException ForTitleTooLong() => new("title", $"Title must be at most {Collection.TitleMaxLength} characters.");

    /// <summary>The description is longer than <see cref="Collection.DescriptionMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>description</c> field.</returns>
    public static CollectionValidationException ForDescriptionTooLong() => new("description", $"Description must be at most {Collection.DescriptionMaxLength} characters.");
}
