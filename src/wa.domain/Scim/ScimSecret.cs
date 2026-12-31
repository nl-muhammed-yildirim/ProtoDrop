using System.Security.Cryptography;
using System.Text;

namespace wa.domain.Scim;

/// <summary>
/// US-039-03 (FR-039-2): format, hashing and comparison of the SCIM bearer secret. Only the SHA-256 hash is stored;
/// the plain secret is shown once at generation (owner decision 2026-12-31).
/// </summary>
public static class ScimSecret
{
    /// <summary>Fixed prefix of every SCIM secret.</summary>
    public const string Prefix = "scim_";

    /// <summary>Number of random bytes behind one secret.</summary>
    public const int RandomBytes = 32;

    /// <summary>Length of a stored hash in bytes (SHA-256).</summary>
    public const int HashBytes = 32;

    /// <summary>Length of a whole secret string: the prefix plus two hex chars per random byte.</summary>
    public const int SecretLength = 5 + (RandomBytes * 2);

    /// <summary>How long the previous secret keeps working after a rotation (US-039-03, AC-039-3).</summary>
    public static readonly TimeSpan RotationGrace = TimeSpan.FromHours(24);

    /// <summary>Time without a successful sync after which the card shows the stale chip (US-039-03).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(7);

    /// <summary>Shortest time between two "last rejected" writes for one organization (US-039-03, EC-039-3).</summary>
    public static readonly TimeSpan RejectedWriteInterval = TimeSpan.FromMinutes(15);

    /// <summary>Creates a new random secret.</summary>
    /// <returns>The prefix followed by 64 lowercase hex characters.</returns>
    public static string Generate() => Prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(RandomBytes));

    /// <summary>Checks the shape of a presented secret without touching the database.</summary>
    /// <param name="secret">The text after <c>Bearer </c>.</param>
    /// <returns><see langword="true"/> when the text is the prefix plus 64 lowercase hex characters.</returns>
    public static bool IsWellFormed(string? secret)
    {
        if (secret is null || secret.Length != SecretLength || !secret.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        for (var i = Prefix.Length; i < secret.Length; i++)
        {
            var c = secret[i];
            if (!(c is >= '0' and <= '9' || c is >= 'a' and <= 'f')) return false;
        }

        return true;
    }

    /// <summary>Hashes a secret for storage and comparison.</summary>
    /// <param name="secret">The full secret string.</param>
    /// <returns>The 32-byte SHA-256 hash of its UTF-8 bytes.</returns>
    public static byte[] Hash(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    /// <summary>Compares a presented hash with a stored one in constant time.</summary>
    /// <param name="presented">Hash of the presented secret.</param>
    /// <param name="stored">Stored hash; <see langword="null"/> when no secret is set.</param>
    /// <returns><see langword="true"/> only when <paramref name="stored"/> is set and equal.</returns>
    public static bool Matches(byte[] presented, byte[]? stored)
    {
        ArgumentNullException.ThrowIfNull(presented);
        var other = stored is { Length: HashBytes } ? stored : new byte[HashBytes];
        var equal = CryptographicOperations.FixedTimeEquals(presented, other);
        return equal && stored is { Length: HashBytes };
    }
}
