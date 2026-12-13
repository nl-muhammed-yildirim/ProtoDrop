namespace wa.domain.Collections;

/// <summary>
/// D-34 (US-068-03): the one rule for showing a collector's name to a contributor without an account. The stored display name is never blank,
/// because sign-up and clearing the name store the part of the email before the at-sign; that default must not be published.
/// </summary>
public static class PublicCollectorName
{
    /// <summary>Decides which name, if any, the public may see.</summary>
    /// <param name="displayName">The stored display name of the collection owner.</param>
    /// <param name="email">The owner's account email; only compared with, never returned.</param>
    /// <param name="accountDeleted">True when the owner deleted the account (AC-068-3.3).</param>
    /// <returns>
    /// The trimmed name; null when the account is deleted, the name is blank, it equals the part of the email before the at-sign (ignoring case),
    /// or it contains an email address (AC-068-3.2).
    /// </returns>
    public static string? Resolve(string? displayName, string email, bool accountDeleted)
    {
        var name = displayName?.Trim();
        if (accountDeleted || string.IsNullOrEmpty(name)) return null;

        var localPart = email.Split('@')[0].Trim(); // the same split that derives the default name
        if (string.Equals(name, localPart, StringComparison.OrdinalIgnoreCase)) return null;

        return ContainsEmailAddress(name) ? null : name;
    }

    /// <summary>True when an at-sign has a non-space character directly on both sides.</summary>
    /// <param name="text">The trimmed display name.</param>
    /// <returns><see langword="true"/> for text that carries an address; a handle such as "@studio" does not.</returns>
    private static bool ContainsEmailAddress(string text)
    {
        for (var i = 1; i < text.Length - 1; i++)
        {
            if (text[i] == '@' && !char.IsWhiteSpace(text[i - 1]) && !char.IsWhiteSpace(text[i + 1])) return true;
        }
        return false;
    }
}
