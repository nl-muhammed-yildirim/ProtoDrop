using System.Net.Mail;
using System.Text.RegularExpressions;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>US-035-01: normalizes the owner's typed invite list (F-TRF-002-5 rules, album validity rule).</summary>
internal static partial class AlbumInviteAddresses
{
    /// <summary>F-TRF-002-5: split, trim, lowercase, de-dup in first-seen order. One invalid address refuses the whole send (D2).</summary>
    /// <param name="raw">The items as sent; each may hold several addresses.</param>
    /// <returns>The unique, lowercase addresses.</returns>
    /// <exception cref="AlbumValidationException">The list is empty, or an address is not valid.</exception>
    internal static IReadOnlyList<string> Normalize(IReadOnlyList<string?> raw)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            foreach (var token in Separators().Split(item))
            {
                if (token.Length == 0) continue;
                var email = token.ToLowerInvariant();
                if (email.Length > CollectionEntry.SenderEmailMaxLength || !IsValidEmail(email)) throw AlbumValidationException.ForEmailsInvalid();
                if (seen.Add(email)) result.Add(email);
            }
        }

        return result.Count == 0 ? throw AlbumValidationException.ForEmailsRequired() : result;
    }

    // Same rule as InviteAlbumContributorHandler.IsValidEmail: the parsed address must equal the input.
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
