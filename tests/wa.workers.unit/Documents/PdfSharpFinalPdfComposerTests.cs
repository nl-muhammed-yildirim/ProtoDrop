using wa.application.UseCases.Documents;
using wa.domain;
using wa.infrastructure.Documents;
using Xunit;

namespace wa.workers.unit.Documents;

/// <summary>US-033-01 (FR-033-2, EC-033-2): the PDFsharp composer.</summary>
public class PdfSharpFinalPdfComposerTests
{
    private static readonly DateTime At = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);

    private static async Task<byte[]> Compose(byte[] source, params FinalSignatureInput[] sigs)
    {
        using var output = new MemoryStream();
        await new PdfSharpFinalPdfComposer().ComposeAsync(new MemoryStream(source), sigs, output, CancellationToken.None);
        return output.ToArray();
    }

    [Fact]
    public async Task PageCountIsPreserved()
    {
        var result = await Compose(DocumentFinalTestData.Pdf(2), new FinalSignatureInput(0, 1, DocumentFinalTestData.Png, At));

        using var doc = DocumentFinalTestData.Open(result);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task PageNumberTwo_AddsXObjectToPageTwoOnly() // EC-033-2
    {
        var result = await Compose(DocumentFinalTestData.Pdf(2), new FinalSignatureInput(0, 2, DocumentFinalTestData.Png, At));

        using var doc = DocumentFinalTestData.Open(result);
        Assert.False(doc.Pages[0].Resources.Elements.ContainsKey("/XObject"));
        Assert.True(doc.Pages[1].Resources.Elements.ContainsKey("/XObject"));
    }

    [Fact]
    public async Task TwoSigners_SamePage_DrawsTwoImagesAndTwoStamps() // AC-033-1
    {
        var result = await Compose(
            DocumentFinalTestData.Pdf(1),
            new FinalSignatureInput(0, 1, DocumentFinalTestData.Png, At),
            new FinalSignatureInput(1, 1, DocumentFinalTestData.RedPng, At.AddDays(1)));

        using var doc = DocumentFinalTestData.Open(result);
        var xobjects = doc.Pages[0].Resources.Elements.GetDictionary("/XObject")!;
        Assert.Equal(2, xobjects.Elements.Count);
        var content = string.Concat(doc.Pages[0].Contents.Elements.Items.Select(i => System.Text.Encoding.Latin1.GetString(((PdfSharp.Pdf.Advanced.PdfContent)((PdfSharp.Pdf.Advanced.PdfReference)i).Value).Stream.UnfilteredValue)));
        Assert.Contains($"({FinalDocumentLayout.FormatStamp(At)}) Tj", content);
        Assert.Contains($"({FinalDocumentLayout.FormatStamp(At.AddDays(1))}) Tj", content);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(content, @"\bTj\b|\bTJ\b").Count);
    }

    [Fact]
    public async Task JpegSignature_IsDrawnWithStamp() // AC-033-1
    {
        var result = await Compose(DocumentFinalTestData.Pdf(1), new FinalSignatureInput(0, 1, DocumentFinalTestData.Jpeg, At));

        using var doc = DocumentFinalTestData.Open(result);
        var xobjects = doc.Pages[0].Resources.Elements.GetDictionary("/XObject")!;
        Assert.Single(xobjects.Elements);
        var content = string.Concat(doc.Pages[0].Contents.Elements.Items.Select(i => System.Text.Encoding.Latin1.GetString(((PdfSharp.Pdf.Advanced.PdfContent)((PdfSharp.Pdf.Advanced.PdfReference)i).Value).Stream.UnfilteredValue)));
        Assert.Contains($"({FinalDocumentLayout.FormatStamp(At)}) Tj", content);
    }

    [Fact]
    public async Task SameInput_GivesEqualByteLengths()
    {
        var source = DocumentFinalTestData.Pdf(2);
        var sig = new FinalSignatureInput(0, 1, DocumentFinalTestData.Png, At);

        Assert.Equal((await Compose(source, sig)).Length, (await Compose(source, sig)).Length);
    }

    [Fact]
    public async Task UnreadableImage_ThrowsSigUnreadable()
    {
        var ex = await Assert.ThrowsAsync<FinalPdfComposeException>(() =>
            Compose(DocumentFinalTestData.Pdf(1), new FinalSignatureInput(0, 1, DocumentFinalTestData.NotAnImage, At)));

        Assert.Equal(DocumentFinalFailure.SigUnreadable, ex.Reason);
    }

    [Fact]
    public async Task UnreadableSource_ThrowsSourceUnreadable()
    {
        var ex = await Assert.ThrowsAsync<FinalPdfComposeException>(() => Compose([1, 2, 3]));

        Assert.Equal(DocumentFinalFailure.SourceUnreadable, ex.Reason);
    }
}
