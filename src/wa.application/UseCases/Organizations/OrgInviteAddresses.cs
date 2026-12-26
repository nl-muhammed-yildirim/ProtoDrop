using System.Net.Mail;
using System.Text.RegularExpressions;
using wa.domain;

namespace wa.application.UseCases.Organizations;

/// <summary>US-040-02: normalizes an admin's typed invite list (F-TRF-002-5 rules, same algorithm as the album invite parser).</summary>
internal static partial class OrgInviteAddresses
{
    /// <summary>Splits on comma, semicolon, whitespace and newlines; trims, lowercases and de-duplicates in first-seen order. One invalid address refuses the whole list.</summary>
    /// <param name="raw">The list as typed.</param>
    /// <returns>The unique, lowercase addresses.</returns>
    /// <exception cref="OrganizationValidationException">The list is empty, or an address is not valid.</exception>
    internal static IReadOnlyList<string> Parse(string? raw)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) throw OrganizationValidationException.ForEmailsInvalid();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in Separators().Split(raw))
        {
            if (token.Length == 0) continue;
            var email = token.ToLowerInvariant();
            if (email.Length > CollectionEntry.SenderEmailMaxLength || !IsValidEmail(email)) throw OrganizationValidationException.ForEmailsInvalid();
            if (seen.Add(email)) result.Add(email);
        }

        return result.Count == 0 ? throw OrganizationValidationException.ForEmailsInvalid() : result;
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"[\r\n,;\s]+")]
    private static partial Regex Separators();
}
