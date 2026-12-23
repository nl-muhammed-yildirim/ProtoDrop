namespace wa.domain;

/// <summary>
/// Closed set of <see cref="Album.Status"/> values (FR-034). Byte constants (not an enum) so they compare with the
/// raw <c>byte</c> column property without casts.
/// </summary>
public static class AlbumStatus
{
    /// <summary>Open for viewing and contributions (stored as 0).</summary>
    public const byte Active = 0;
    /// <summary>Closed by the owner (stored as 1).</summary>
    public const byte Closed = 1;

    /// <summary>Wire name of a stored album status.</summary>
    /// <param name="status">The stored <see cref="AlbumStatus"/> byte.</param>
    /// <returns><c>active</c> or <c>closed</c>.</returns>
    public static string WireName(byte status) => status == Active ? "active" : "closed";

    /// <summary>Parses a wire name (inverse of <see cref="WireName"/>); exact match only.</summary>
    /// <param name="wire">The wire name, e.g. from a request body.</param>
    /// <returns>The status byte, or null when the name is not <c>active</c> or <c>closed</c>.</returns>
    public static byte? FromWireName(string? wire) => wire switch { "active" => Active, "closed" => Closed, _ => null };
}
