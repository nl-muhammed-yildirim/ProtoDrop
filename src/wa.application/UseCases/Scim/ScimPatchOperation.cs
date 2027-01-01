using System.Text.Json;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: one PATCH operation as sent by the client.</summary>
/// <param name="Op">Lower-case operation: <c>add</c>, <c>replace</c> or <c>remove</c>.</param>
/// <param name="Path">The SCIM path, or null for a path-less operation.</param>
/// <param name="Value">The raw value, or null when the operation carries none.</param>
public sealed record ScimPatchOperation(string Op, string? Path, JsonElement? Value);
