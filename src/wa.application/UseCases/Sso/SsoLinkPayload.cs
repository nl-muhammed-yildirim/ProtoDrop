using System.Text.Json.Serialization;

namespace wa.application.UseCases.Sso;

/// <summary>Content of the signed <c>wa.sso.link</c> cookie (D6). Ids and the external id only; no email.</summary>
/// <param name="V">Format version, 1.</param>
/// <param name="Uid">The existing account that must prove itself by a normal sign-in.</param>
/// <param name="OrgId">Organization id.</param>
/// <param name="Slug">Organization slug.</param>
/// <param name="Ext">The external id to link, <c>{orgId:n}:{subject}</c>.</param>
/// <param name="Exp">Expiry as Unix seconds.</param>
public sealed record SsoLinkPayload(
    [property: JsonPropertyName("v")] int V,
    [property: JsonPropertyName("uid")] Guid Uid,
    [property: JsonPropertyName("orgId")] Guid OrgId,
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("ext")] string Ext,
    [property: JsonPropertyName("exp")] long Exp);
