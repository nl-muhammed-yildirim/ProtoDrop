using System.Globalization;

namespace wa.application.UseCases.Albums;

/// <summary>Why a contribution was refused; the API maps each to a problem code.</summary>
public enum AlbumContributionReason
{
    /// <summary>No link token and no session.</summary>
    Unauthenticated,

    /// <summary>Unknown album, unknown or foreign link, or a session that does not own the album.</summary>
    NotFound,

    /// <summary>The link was re-issued or has expired (EC-036-4).</summary>
    LinkUpdated,

    /// <summary>The album is closed to contributors (AC-036-4).</summary>
    Closed,

    /// <summary>The files would take the album past its size cap (EC-036-3).</summary>
    Full
}

/// <summary>A contribution or invite was refused (US-036-01).</summary>
public sealed class AlbumContributionException : Exception
{
    private AlbumContributionException(AlbumContributionReason reason, string message) : base(message) => Reason = reason;

    /// <summary>Why it was refused.</summary>
    public AlbumContributionReason Reason { get; }

    /// <summary>Builds the refusal for a reason other than <see cref="AlbumContributionReason.Full"/>.</summary>
    /// <param name="reason">Why it was refused.</param>
    /// <returns>A new exception with the user-facing text.</returns>
    public static AlbumContributionException For(AlbumContributionReason reason) => new(reason, reason switch
    {
        AlbumContributionReason.Unauthenticated => "Sign in or use your contributor link.",
        AlbumContributionReason.LinkUpdated => "Your contributor link has been updated — ask for a new one.",
        AlbumContributionReason.Closed => "This album is closed.",
        AlbumContributionReason.Full => "This album is full.",
        _ => "Not found."
    });

    /// <summary>The album cap would be passed (EC-036-3); the text names the cap.</summary>
    /// <param name="maxSizeBytes">The album's cap in bytes.</param>
    /// <returns>A new exception for <see cref="AlbumContributionReason.Full"/>.</returns>
    public static AlbumContributionException ForFull(long maxSizeBytes) =>
        new(AlbumContributionReason.Full, $"This album can hold at most {FormatSize(maxSizeBytes)}.");

    // TransferSizeExceededException.FormatGib prints "0.0 GB" for a small cap, so the cap uses its own unit choice.
    private static string FormatSize(long bytes)
    {
        const double Kb = 1024, Mb = Kb * 1024, Gb = Mb * 1024;
        var (value, unit) = bytes >= Gb ? (bytes / Gb, "GB") : bytes >= Mb ? (bytes / Mb, "MB") : bytes >= Kb ? (bytes / Kb, "KB") : (bytes, "bytes");
        return $"{value.ToString("0.#", CultureInfo.InvariantCulture)} {unit}";
    }
}
