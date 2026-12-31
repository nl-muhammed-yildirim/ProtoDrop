using System.Text.Json.Serialization;

namespace wa.application.UseCases.Sso;

/// <summary>Content of the signed <c>wa.sso.state</c> cookie (D9). Ids and random values only; no PII.</summary>
/// <param name="V">Format version, 1.</param>
/// <param name="Slug">Organization slug of the request.</param>
/// <param name="OrgId">Organization id.</param>
/// <param name="Uid">Session user who started the flow.</param>
/// <param name="Mode">Flow mode; only <c>test</c> is built.</param>
/// <param name="State">The OAuth state value.</param>
/// <param name="Nonce">The OIDC nonce.</param>
/// <param name="Cv">The PKCE code verifier.</param>
/// <param name="Exp">Expiry as Unix seconds.</param>
public sealed record SsoStatePayload(
    [property: JsonPropertyName("v")] int V,
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("orgId")] Guid OrgId,
    [property: JsonPropertyName("uid")] Guid Uid,
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("nonce")] string Nonce,
    [property: JsonPropertyName("cv")] string Cv,
    [property: JsonPropertyName("exp")] long Exp);
