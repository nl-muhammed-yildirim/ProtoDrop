using System.Net.Mail;
using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>US-030-01 (FR-030-1): normalizes the owner's ordered signer list. The list position is the signing order.</summary>
public static class DocumentSigners
{
    /// <summary>Trims and lower-cases every item, drops empty items and validates each address. Keeps duplicates and the owner's own address (EC-030-3, EC-030-1).</summary>
    /// <param name="raw">The items as sent, in signing order.</param>
    /// <returns>The normalized addresses in the same order; the 1-based position of an address is its signing order.</returns>
    /// <exception cref="DocumentValidationException">The list is empty, or an address is not valid.</exception>
    public static IReadOnlyList<string> Normalize(IReadOnlyList<string?> raw)
    {
        var result = new List<string>();
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            var email = item.Trim().ToLowerInvariant();
            if (email.Length > CollectionEntry.SenderEmailMaxLength || !IsValidEmail(email)) throw DocumentValidationException.ForSignerInvalid();
            result.Add(email);
        }

        return result.Count == 0 ? throw DocumentValidationException.ForSignersRequired() : result;
    }

    // Same rule as AlbumInviteAddresses: the parsed address must equal the input.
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
}
