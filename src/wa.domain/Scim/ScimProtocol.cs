namespace wa.domain.Scim;

/// <summary>Constants of the SCIM 2.0 User protocol subset (RFC 7643/7644) that ProtoDrop speaks (F-ENT-002).</summary>
public static class ScimProtocol
{
    /// <summary>Schema URN of the core User resource.</summary>
    public const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    /// <summary>Schema URN of a list response.</summary>
    public const string ListResponseSchema = "urn:ietf:params:scim:api:messages:2.0:ListResponse";

    /// <summary>Schema URN of a PATCH request.</summary>
    public const string PatchOpSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";

    /// <summary>First index of a list request that sends no <c>startIndex</c>; SCIM indexes are 1-based (RFC 7644 section 3.4.2.4).</summary>
    public const int DefaultStartIndex = 1;

    /// <summary>Page size of a list request that sends no <c>count</c> (FR-039-7).</summary>
    public const int DefaultCount = 100;

    /// <summary>Largest page size of a list request (FR-039-7).</summary>
    public const int MaxCount = 500;

    /// <summary>Event action: a user resource was created.</summary>
    public const string ActionCreated = "created";

    /// <summary>Event action: a user resource changed without an active flip.</summary>
    public const string ActionUpdated = "updated";

    /// <summary>Event action: a user was deactivated.</summary>
    public const string ActionDeactivated = "deactivated";

    /// <summary>Event action: a deactivated user was reactivated.</summary>
    public const string ActionReactivated = "reactivated";

    /// <summary>Event action: a user resource was deleted.</summary>
    public const string ActionDeleted = "deleted";
}
