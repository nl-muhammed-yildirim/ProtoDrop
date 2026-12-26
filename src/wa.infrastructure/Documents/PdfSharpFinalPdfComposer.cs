using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.infrastructure.Documents;

/// <summary>
/// US-033-01 (FR-033-2, EC-033-2): merges signature images and date stamps into the source PDF with PDFsharp (ADR-020 / D-40, MIT 6.2.x).
/// PNG and JPEG are supported; anything else fails with <see cref="DocumentFinalFailure.SigUnreadable"/>.
/// </summary>
public sealed class PdfSharpFinalPdfComposer : IFinalPdfComposer
{
    private const string FontFamily = "SegoeWP";
    private const double StampFontSize = 8;

    static PdfSharpFinalPdfComposer()
    {
        // Process-static: the package-shipped face keeps the output deterministic on Linux workers with no font asset.
        GlobalFontSettings.FontResolver ??= new SingleFaceFontResolver();
    }

    /// <inheritdoc />
    public Task ComposeAsync(Stream source, IReadOnlyList<FinalSignatureInput> signatures, Stream output, CancellationToken ct)
    {
        PdfDocument document;
        try
        {
            var copy = new MemoryStream();
            source.CopyTo(copy);
            copy.Position = 0;
            document = PdfReader.Open(copy, PdfDocumentOpenMode.Modify);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FinalPdfComposeException(DocumentFinalFailure.SourceUnreadable, ex);
        }

        using (document)
        {
            var font = new XFont(FontFamily, StampFontSize);
            foreach (var sig in signatures)
            {
                ct.ThrowIfCancellationRequested();
                var page = document.Pages[0];
                XImage image;
                try
                {
                    image = XImage.FromStream(new MemoryStream(sig.Image, writable: false));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new FinalPdfComposeException(DocumentFinalFailure.SigUnreadable, ex);
                }

                using (image)
                {
                    var placement = FinalDocumentLayout.Place(sig.PageNumber, document.PageCount, sig.SignerIndex, page.Width.Point, page.Height.Point);
                    page = document.Pages[placement.PageIndex];
                    placement = FinalDocumentLayout.Place(sig.PageNumber, document.PageCount, sig.SignerIndex, page.Width.Point, page.Height.Point);

                    using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                    var scale = Math.Min(placement.Width / image.PointWidth, placement.Height / image.PointHeight);
                    gfx.DrawImage(image, placement.X, placement.Y, image.PointWidth * scale, image.PointHeight * scale);
                    gfx.DrawString(FinalDocumentLayout.FormatStamp(sig.SignedAtUtc), font, XBrushes.Black, new XPoint(placement.StampX, placement.StampY));
                }
            }

            document.Save(output, false);
        }

        return Task.CompletedTask;
    }

    private sealed class SingleFaceFontResolver : IFontResolver
    {
        private const string Face = "SegoeWP";

        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(Face);

        public byte[]? GetFont(string faceName) => PdfSharp.WPFonts.FontDataHelper.SegoeWP;
    }
}
