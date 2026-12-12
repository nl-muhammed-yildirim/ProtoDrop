using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>A collection field failed validation; the endpoint maps it to 400 VALIDATION with <see cref="Field"/> as the error field.</summary>
public sealed class CollectionValidationException : Exception
{
    private CollectionValidationException(string field, string message) : base(message) => Field = field;

    /// <summary>The request field that failed: <c>title</c>, <c>description</c>, <c>dueAt</c>, <c>files</c>, <c>senderName</c>, <c>senderEmail</c> or <c>status</c>.</summary>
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

    /// <summary>The due date is not a parseable ISO-8601 date-time.</summary>
    /// <returns>A new exception for the <c>dueAt</c> field.</returns>
    public static CollectionValidationException ForDueAtInvalid() => new("dueAt", "Due date must be an ISO 8601 date-time.");

    /// <summary>The new due date of a re-open is not in the future (US-028-03).</summary>
    /// <returns>A new exception for the <c>dueAt</c> field.</returns>
    public static CollectionValidationException ForDueAtNotFuture() => new("dueAt", "Due date must be in the future.");

    /// <summary>The collection requires files and the submission carries none.</summary>
    /// <returns>A new exception for the <c>files</c> field.</returns>
    public static CollectionValidationException ForFilesRequired() => new("files", "Add at least one file.");

    /// <summary>The contributor name is longer than <see cref="CollectionEntry.SenderNameMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>senderName</c> field.</returns>
    public static CollectionValidationException ForSenderNameTooLong() => new("senderName", $"Name must be at most {CollectionEntry.SenderNameMaxLength} characters.");

    /// <summary>The contributor email is longer than <see cref="CollectionEntry.SenderEmailMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>senderEmail</c> field.</returns>
    public static CollectionValidationException ForSenderEmailTooLong() => new("senderEmail", $"Email must be at most {CollectionEntry.SenderEmailMaxLength} characters.");

    /// <summary>The collection requires a contributor name and none was given.</summary>
    /// <returns>A new exception for the <c>senderName</c> field.</returns>
    public static CollectionValidationException ForSenderNameRequired() => new("senderName", "Enter your name.");

    /// <summary>The collection requires a contributor email and none was given.</summary>
    /// <returns>A new exception for the <c>senderEmail</c> field.</returns>
    public static CollectionValidationException ForSenderEmailRequired() => new("senderEmail", "Enter your email.");

    /// <summary>The contributor email is not a valid address (EC-026-5).</summary>
    /// <returns>A new exception for the <c>senderEmail</c> field.</returns>
    public static CollectionValidationException ForSenderEmailInvalid() => new("senderEmail", "Enter a valid email address.");

    /// <summary>The requested entry status is not accepted, declined or done (US-027-03).</summary>
    /// <returns>A new exception for the <c>status</c> field.</returns>
    public static CollectionValidationException ForEntryStatusInvalid() => new("status", "Status must be accepted, declined or done.");

    /// <summary>The entry is already done and its status can no longer change (EC-027-3).</summary>
    /// <returns>A new exception for the <c>status</c> field.</returns>
    public static CollectionValidationException ForEntryDone() => new("status", "This submission is done; its status can no longer change.");
}
