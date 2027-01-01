using System.Net.Mail;
using wa.domain.Scim;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: the attributes a SCIM client can set on a user, already parsed from JSON.</summary>
/// <param name="UserName">SCIM <c>userName</c>; the sign-in email of the user.</param>
/// <param name="ExternalId">SCIM <c>externalId</c>, or null.</param>
/// <param name="DisplayName">SCIM <c>displayName</c>, or null.</param>
/// <param name="GivenName">SCIM <c>name.givenName</c>, or null.</param>
/// <param name="FamilyName">SCIM <c>name.familyName</c>, or null.</param>
/// <param name="WorkEmail">The work email value, or null.</param>
/// <param name="Active">SCIM <c>active</c>.</param>
public sealed record ScimUserWrite(string UserName, string? ExternalId, string? DisplayName, string? GivenName, string? FamilyName, string? WorkEmail, bool Active)
{
    /// <summary>Checks presence and length of every attribute.</summary>
    /// <exception cref="ScimRequestException">A required value is blank, or a value is longer than its column (400 <c>invalidValue</c>).</exception>
    public void EnsureValid()
    {
        if (string.IsNullOrWhiteSpace(UserName)) throw ScimRequestException.InvalidValue("userName is required.");
        if (UserName.Length > ScimUser.UserNameMaxLength) throw ScimRequestException.InvalidValue("userName is too long.");
        if (!IsEmail(UserName.Trim())) throw ScimRequestException.InvalidValue("userName must be an email address.");
        if (ExternalId is { Length: > ScimUser.ExternalIdMaxLength }) throw ScimRequestException.InvalidValue("externalId is too long.");
        if (DisplayName is { Length: > ScimUser.DisplayNameMaxLength }) throw ScimRequestException.InvalidValue("displayName is too long.");
        if (GivenName is { Length: > ScimUser.NamePartMaxLength }) throw ScimRequestException.InvalidValue("name.givenName is too long.");
        if (FamilyName is { Length: > ScimUser.NamePartMaxLength }) throw ScimRequestException.InvalidValue("name.familyName is too long.");
        if (WorkEmail is { Length: > ScimUser.UserNameMaxLength }) throw ScimRequestException.InvalidValue("emails value is too long.");
    }

    // Same rule as signup (MailAddress parses), plus: the parsed address must equal the input, so "Name <a@b.c>" is no sign-in email.
    private static bool IsEmail(string email)
    {
        try
        {
            return string.Equals(new MailAddress(email).Address, email, StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
