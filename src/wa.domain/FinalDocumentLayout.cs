using System.Globalization;

namespace wa.domain;

/// <summary>US-033-01 (FR-033-2): where one signature and its date stamp land on the final PDF. Coordinates are PDF points, origin top-left.</summary>
/// <param name="PageIndex">Zero-based page index.</param>
/// <param name="X">Left edge of the signature box.</param>
/// <param name="Y">Top edge of the signature box.</param>
/// <param name="Width">Box width.</param>
/// <param name="Height">Box height.</param>
/// <param name="StampX">Left edge of the date stamp text.</param>
/// <param name="StampY">Baseline of the date stamp text.</param>
public readonly record struct SignaturePlacement(int PageIndex, double X, double Y, double Width, double Height, double StampX, double StampY);

/// <summary>Closed set of reasons a final PDF could not be generated (EC-033-1); carried in <c>document.final_failed</c>.</summary>
public static class DocumentFinalFailure
{
    /// <summary>A signature image blob is missing.</summary>
    public const string SigMissing = "sig-missing";

    /// <summary>A signature image could not be read as PNG or JPEG.</summary>
    public const string SigUnreadable = "sig-unreadable";

    /// <summary>The source PDF could not be opened.</summary>
    public const string SourceUnreadable = "source-unreadable";
}

/// <summary>US-033-01 (EC-033-2): pure placement math for the final PDF. Layout constants are not Limits Registry values.</summary>
public static class FinalDocumentLayout
{
    /// <summary>Signature box width in points.</summary>
    public const double SignatureWidth = 144;

    /// <summary>Signature box height in points.</summary>
    public const double SignatureHeight = 48;

    /// <summary>Height reserved for the date stamp line.</summary>
    public const double StampHeight = 12;

    /// <summary>Gap between neighbouring boxes.</summary>
    public const double Gap = 8;

    /// <summary>Page margin on the left and bottom.</summary>
    public const double Margin = 36;

    /// <summary>Computes the placement for one signer.</summary>
    /// <param name="pageNumber">One-based target page; outside 1..pageCount falls back to page 1.</param>
    /// <param name="pageCount">Number of pages in the source.</param>
    /// <param name="signerIndex">Zero-based index over all signers (Order - 1).</param>
    /// <param name="pageWidth">Page width in points.</param>
    /// <param name="pageHeight">Page height in points.</param>
    /// <returns>The placement.</returns>
    public static SignaturePlacement Place(int pageNumber, int pageCount, int signerIndex, double pageWidth, double pageHeight)
    {
        var pageIndex = pageNumber >= 1 && pageNumber <= pageCount ? pageNumber - 1 : 0;
        var index = Math.Max(0, signerIndex);
        var perRow = Math.Max(1, (int)Math.Floor((pageWidth - (2 * Margin) + Gap) / (SignatureWidth + Gap)));
        var col = index % perRow;
        var row = index / perRow;

        var x = Margin + (col * (SignatureWidth + Gap));
        var y = pageHeight - Margin - StampHeight - SignatureHeight - (row * (SignatureHeight + StampHeight + Gap));
        return new SignaturePlacement(pageIndex, x, y, SignatureWidth, SignatureHeight, x, y + SignatureHeight + StampHeight);
    }

    /// <summary>Formats the date stamp as <c>yyyy-MM-dd HH:mm UTC</c>, invariant culture; the value is read as UTC.</summary>
    /// <param name="signedAtUtc">The sign instant.</param>
    /// <returns>The stamp text.</returns>
    public static string FormatStamp(DateTime signedAtUtc)
        => signedAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
