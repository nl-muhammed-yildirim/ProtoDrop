using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-02: the attributes a SCIM client can set on a group, already parsed from JSON.</summary>
/// <param name="DisplayName">SCIM <c>displayName</c>; the group name.</param>
/// <param name="ExternalId">SCIM <c>externalId</c>, or null.</param>
/// <param name="Members">Ids of the member SCIM user resources, without duplicates.</param>
public sealed record ScimGroupWrite(string DisplayName, string? ExternalId, IReadOnlyList<Guid> Members)
{
    /// <summary>Checks presence and length of the attributes.</summary>
    /// <exception cref="ScimRequestException">A value is blank, too long, holds a control character, or a member appears twice (400 <c>invalidValue</c>).</exception>
    public void EnsureValid()
    {
        var name = DisplayName?.Trim();
        if (string.IsNullOrEmpty(name)) throw ScimRequestException.InvalidValue("displayName is required.");
        if (name.Length > ScimGroup.NameMaxLength) throw ScimRequestException.InvalidValue("displayName is too long.");
        if (name.Any(char.IsControl)) throw ScimRequestException.InvalidValue("displayName must not hold control characters.");
        if (ExternalId is { Length: > ScimGroup.ExternalIdMaxLength }) throw ScimRequestException.InvalidValue("externalId is too long.");
        if (Members.Distinct().Count() != Members.Count) throw ScimRequestException.InvalidValue("A member is listed twice.");
    }
}
