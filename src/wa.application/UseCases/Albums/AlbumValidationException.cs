using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>An album field failed validation; the endpoint maps it to 400 VALIDATION with <see cref="Field"/> as the error field.</summary>
public sealed class AlbumValidationException : Exception
{
    private AlbumValidationException(string field, string message) : base(message) => Field = field;

    /// <summary>The request field that failed: <c>title</c>, <c>maxSizeBytes</c>, <c>password</c>, <c>email</c>, <c>files</c> or <c>contributorName</c>.</summary>
    public string Field { get; }

    /// <summary>The title is empty after normalization.</summary>
    /// <returns>A new exception for the <c>title</c> field.</returns>
    public static AlbumValidationException ForTitleRequired() => new("title", "Title is required.");

    /// <summary>The title is longer than <see cref="Album.TitleMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>title</c> field.</returns>
    public static AlbumValidationException ForTitleTooLong() => new("title", $"Title must be at most {Album.TitleMaxLength} characters.");

    /// <summary>The size cap is below 1 byte or above the plan storage quota (AC-034-4).</summary>
    /// <returns>A new exception for the <c>maxSizeBytes</c> field.</returns>
    public static AlbumValidationException ForMaxSizeOutOfRange() => new("maxSizeBytes", "Maximum size must be between 1 byte and your plan's storage quota.");

    /// <summary>The unlock request carried no password (US-034-02).</summary>
    /// <returns>A new exception for the <c>password</c> field.</returns>
    public static AlbumValidationException ForPasswordMissing() => new("password", "A password is required to open this album.");

    /// <summary>The invited address is empty, too long or not a bare email address (US-036-01).</summary>
    /// <returns>A new exception for the <c>email</c> field.</returns>
    public static AlbumValidationException ForEmailInvalid() => new("email", "Enter a valid email address.");

    /// <summary>A contribution finalize carried no files (US-036-01).</summary>
    /// <returns>A new exception for the <c>files</c> field.</returns>
    public static AlbumValidationException ForFilesRequired() => new("files", "Add at least one file.");

    /// <summary>The contributor name is longer than <see cref="ContributorToken.NameMaxLength"/> (FR-036-5).</summary>
    /// <returns>A new exception for the <c>contributorName</c> field.</returns>
    public static AlbumValidationException ForContributorNameTooLong() => new("contributorName", $"Name must be at most {ContributorToken.NameMaxLength} characters.");

    /// <summary>The requested status is not <c>active</c> or <c>closed</c> (US-036-04).</summary>
    /// <returns>A new exception for the <c>status</c> field.</returns>
    public static AlbumValidationException ForStatusInvalid() => new("status", "Status must be active or closed.");
}
