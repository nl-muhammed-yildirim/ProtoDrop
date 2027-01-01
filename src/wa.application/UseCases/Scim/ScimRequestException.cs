namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (D2): a SCIM request the server refuses. The endpoint writes it as an RFC 7644 error with <see cref="Status"/> and <see cref="ScimType"/>.</summary>
public sealed class ScimRequestException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ScimRequestException"/> class.</summary>
    /// <param name="status">HTTP status of the error.</param>
    /// <param name="scimType">RFC 7644 <c>scimType</c> keyword, or null when the status says it all.</param>
    /// <param name="detail">Human-readable detail; never personal data or a secret.</param>
    public ScimRequestException(int status, string? scimType, string detail) : base(detail)
    {
        Status = status;
        ScimType = scimType;
    }

    /// <summary>HTTP status of the error.</summary>
    public int Status { get; }

    /// <summary>RFC 7644 <c>scimType</c> keyword, or null.</summary>
    public string? ScimType { get; }

    /// <summary>The value was missing or not usable.</summary>
    /// <param name="detail">Detail text.</param>
    /// <returns>A 400 <c>invalidValue</c> exception.</returns>
    public static ScimRequestException InvalidValue(string detail) => new(400, "invalidValue", detail);

    /// <summary>The resource does not exist in this organization.</summary>
    /// <returns>A 404 <c>noTarget</c> exception.</returns>
    public static ScimRequestException NotFound() => new(404, "noTarget", "Resource not found.");

    /// <summary>The userName is already taken in this organization.</summary>
    /// <returns>A 409 <c>uniqueness</c> exception.</returns>
    public static ScimRequestException Conflict() => new(409, "uniqueness", "A user with this userName already exists.");

    /// <summary>The change would end the membership of the organization's last active admin (owner decision: keep the admin, block the sync).</summary>
    /// <returns>A 409 exception without a <c>scimType</c>.</returns>
    public static ScimRequestException LastAdmin() => new(409, null, "The last active administrator of the organization cannot be deactivated.");

    /// <summary>The group displayName is already taken in this organization (US-039-02).</summary>
    /// <returns>A 409 <c>uniqueness</c> exception.</returns>
    public static ScimRequestException GroupConflict() => new(409, "uniqueness", "A group with this displayName already exists.");

    /// <summary>A member id is unknown, or belongs to another organization. One text for both, so nothing leaks across organizations (US-039-02).</summary>
    /// <returns>A 400 <c>invalidValue</c> exception.</returns>
    public static ScimRequestException UnknownMember() => new(400, "invalidValue", "A member is not a user of this organization.");
}
