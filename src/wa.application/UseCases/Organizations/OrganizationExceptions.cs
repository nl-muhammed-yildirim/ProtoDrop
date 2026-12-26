using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-01 (D-07, D6): the plan is not Business, or the user already belongs to an organization. The endpoint maps it to 403 FORBIDDEN.</summary>
public sealed class OrganizationForbiddenException : Exception
{
    private OrganizationForbiddenException(string message) : base(message) { }

    /// <summary>The caller's plan is not Business.</summary>
    /// <returns>A new exception.</returns>
    public static OrganizationForbiddenException ForPlan() => new("Organizations require the Business plan.");

    /// <summary>The caller already has an active membership.</summary>
    /// <returns>A new exception.</returns>
    public static OrganizationForbiddenException ForAlreadyMember() => new("You already belong to an organization.");
}

/// <summary>An organization field failed validation; the endpoint maps it to 400 VALIDATION with <see cref="Field"/> as the error field.</summary>
public sealed class OrganizationValidationException : Exception
{
    private OrganizationValidationException(string field, string message) : base(message) => Field = field;

    /// <summary>The request field that failed: <c>name</c>, <c>slug</c> or <c>region</c>.</summary>
    public string Field { get; }

    /// <summary>The name is empty after normalization.</summary>
    /// <returns>A new exception for the <c>name</c> field.</returns>
    public static OrganizationValidationException ForNameRequired() => new("name", "Name is required.");

    /// <summary>The name is longer than <see cref="Organization.NameMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>name</c> field.</returns>
    public static OrganizationValidationException ForNameTooLong() => new("name", $"Name must be at most {Organization.NameMaxLength} characters.");

    /// <summary>The slug is missing or breaks the slug rule.</summary>
    /// <returns>A new exception for the <c>slug</c> field.</returns>
    public static OrganizationValidationException ForSlugInvalid() =>
        new("slug", $"Choose a slug of {Organization.SlugMinLength} to {Organization.SlugMaxLength} characters: letters a-z, digits and hyphens.");

    /// <summary>The region is not the EU value (D-41).</summary>
    /// <returns>A new exception for the <c>region</c> field.</returns>
    public static OrganizationValidationException ForRegionInvalid() => new("region", "Only the European Union region is available.");
}

/// <summary>EC-040-5: the slug is taken. The endpoint maps it to 409 ORG_SLUG_TAKEN with the suggestions as errors[] items.</summary>
public sealed class OrgSlugTakenException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrgSlugTakenException"/> class.</summary>
    /// <param name="suggestions">Free slugs to offer instead; may be empty.</param>
    public OrgSlugTakenException(IReadOnlyList<string> suggestions) : base("That slug is taken.") => Suggestions = suggestions;

    /// <summary>Free slugs to offer instead.</summary>
    public IReadOnlyList<string> Suggestions { get; }
}

/// <summary>The session user no longer exists or was deleted; the endpoint maps it to 401 UNAUTHENTICATED.</summary>
public sealed class OrganizationUserMissingException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OrganizationUserMissingException"/> class.</summary>
    public OrganizationUserMissingException() : base("The user does not exist.") { }
}
