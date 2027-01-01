using wa.domain.Scim;

namespace wa.api.Endpoints;

/// <summary>US-039-02 (G8, RFC 7644 section 4): the static discovery documents. They describe only what ProtoDrop reads and writes.</summary>
internal static class ScimDiscoveryJson
{
    /// <summary>Builds the ServiceProviderConfig resource.</summary>
    /// <param name="location">Absolute URL of the resource.</param>
    /// <returns>An object that serializes to the RFC 7643 ServiceProviderConfig.</returns>
    public static Dictionary<string, object?> ServiceProviderConfig(string location) => new()
    {
        ["schemas"] = new[] { ScimProtocol.ServiceProviderConfigSchema },
        ["patch"] = new Dictionary<string, object?> { ["supported"] = true },
        ["bulk"] = new Dictionary<string, object?> { ["supported"] = false, ["maxOperations"] = 0, ["maxPayloadSize"] = 0 },
        ["filter"] = new Dictionary<string, object?> { ["supported"] = true, ["maxResults"] = ScimProtocol.MaxCount },
        ["changePassword"] = new Dictionary<string, object?> { ["supported"] = false },
        ["sort"] = new Dictionary<string, object?> { ["supported"] = false },
        ["etag"] = new Dictionary<string, object?> { ["supported"] = false },
        ["authenticationSchemes"] = new[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "oauthbearertoken",
                ["name"] = "Bearer token",
                ["description"] = "Authentication with the SCIM secret of the organization as a bearer token.",
                ["primary"] = true,
            },
        },
        ["meta"] = new Dictionary<string, object?> { ["resourceType"] = "ServiceProviderConfig", ["location"] = location },
    };

    /// <summary>Builds the ResourceType documents (User and Group).</summary>
    /// <param name="baseUrl">The SCIM base URL of the organization, without a trailing slash.</param>
    /// <returns>The two documents, User first.</returns>
    public static IReadOnlyList<Dictionary<string, object?>> ResourceTypes(string baseUrl) =>
    [
        ResourceType("User", "/Users", "User account", ScimProtocol.UserSchema, baseUrl),
        ResourceType("Group", "/Groups", "Group", ScimProtocol.GroupSchema, baseUrl),
    ];

    /// <summary>Builds the Schema documents (User and Group).</summary>
    /// <param name="baseUrl">The SCIM base URL of the organization, without a trailing slash.</param>
    /// <returns>The two documents, User first.</returns>
    public static IReadOnlyList<Dictionary<string, object?>> Schemas(string baseUrl) =>
    [
        Schema(ScimProtocol.UserSchema, "User", "User account", baseUrl,
        [
            Attr("userName", "string", required: true, uniqueness: "server"),
            Attr("externalId", "string"),
            Attr("displayName", "string"),
            Attr("name", "complex", subAttributes: [Attr("givenName", "string"), Attr("familyName", "string")]),
            Attr("emails", "complex", multiValued: true, subAttributes: [Attr("value", "string"), Attr("type", "string"), Attr("primary", "boolean")]),
            Attr("active", "boolean"),
        ]),
        Schema(ScimProtocol.GroupSchema, "Group", "Group", baseUrl,
        [
            Attr("displayName", "string", required: true, uniqueness: "server"),
            Attr("externalId", "string"),
            Attr("members", "complex", multiValued: true, subAttributes: [Attr("value", "string"), Attr("$ref", "reference", mutability: "immutable")]),
        ]),
    ];

    /// <summary>Builds a ListResponse around already built documents.</summary>
    /// <param name="resources">The documents.</param>
    /// <returns>An object that serializes to an RFC 7644 ListResponse.</returns>
    public static Dictionary<string, object?> List(IReadOnlyList<Dictionary<string, object?>> resources) => new()
    {
        ["schemas"] = new[] { ScimProtocol.ListResponseSchema },
        ["totalResults"] = resources.Count,
        ["startIndex"] = ScimProtocol.DefaultStartIndex,
        ["itemsPerPage"] = resources.Count,
        ["Resources"] = resources,
    };

    private static Dictionary<string, object?> ResourceType(string name, string endpoint, string description, string schema, string baseUrl) => new()
    {
        ["schemas"] = new[] { ScimProtocol.ResourceTypeSchema },
        ["id"] = name,
        ["name"] = name,
        ["endpoint"] = endpoint,
        ["description"] = description,
        ["schema"] = schema,
        ["meta"] = new Dictionary<string, object?> { ["resourceType"] = "ResourceType", ["location"] = $"{baseUrl}/ResourceTypes/{name}" },
    };

    private static Dictionary<string, object?> Schema(string id, string name, string description, string baseUrl, IReadOnlyList<Dictionary<string, object?>> attributes) => new()
    {
        ["schemas"] = new[] { ScimProtocol.SchemaSchema },
        ["id"] = id,
        ["name"] = name,
        ["description"] = description,
        ["attributes"] = attributes,
        ["meta"] = new Dictionary<string, object?> { ["resourceType"] = "Schema", ["location"] = $"{baseUrl}/Schemas/{id}" },
    };

    private static Dictionary<string, object?> Attr(string name, string type, bool required = false, bool multiValued = false, string uniqueness = "none", string mutability = "readWrite", IReadOnlyList<Dictionary<string, object?>>? subAttributes = null)
    {
        var a = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["type"] = type,
            ["multiValued"] = multiValued,
            ["required"] = required,
            ["mutability"] = mutability,
            ["returned"] = "default",
            ["uniqueness"] = uniqueness,
        };
        if (subAttributes is not null) a["subAttributes"] = subAttributes;
        return a;
    }
}
