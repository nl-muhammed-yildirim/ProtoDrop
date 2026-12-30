using wa.domain;
using wa.domain.Collections;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-01 name rule shared by create (TA-4.2 #50) and rename (#58): line breaks become one space, the text is trimmed, emoji stay; 1 to Organization.NameMaxLength UTF-16 units.</summary>
internal static class OrganizationName
{
    /// <summary>Normalizes and checks an organization name.</summary>
    /// <param name="raw">The name as sent; may be null.</param>
    /// <returns>The normalized name.</returns>
    /// <exception cref="OrganizationValidationException">The name is empty after normalization or too long.</exception>
    internal static string Validate(string? raw)
    {
        var name = CollectionText.NormalizeTitle(raw);
        if (name.Length == 0) throw OrganizationValidationException.ForNameRequired();
        if (name.Length > Organization.NameMaxLength) throw OrganizationValidationException.ForNameTooLong();
        return name;
    }
}
