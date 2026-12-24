using wa.application.UseCases.Documents;
using wa.application.UseCases.Transfers;
using wa.application.unit.Albums;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-030-01 (AC-030-5, EC-030-5, D-40): the draft step of a document send.</summary>
public class CreateDocumentDraftHandlerTests
{
    private static Task<CreateDocumentDraftResult> Run(bool sign, params CreateDraftFile[] files) =>
        new CreateDocumentDraftHandler(new StubSignPlan(sign), new StubMinter())
            .Handle(new CreateDocumentDraftCommand(Guid.NewGuid(), files), CancellationToken.None);

    private static CreateDraftFile Pdf(long size = 100, string name = "Contract.PDF") => new() { Name = name, SizeBytes = size, ContentType = "application/pdf" };

    [Fact]
    public async Task Pro_MintsOneSlot_TwoHourTtl()
    {
        var result = await Run(true, Pdf());

        var slot = Assert.Single(result.Files);
        Assert.Equal(7200, result.ExpiresInSec);
        Assert.Contains($"/staging/{result.DraftId:n}/f/{slot.FileId:n}", slot.UploadUrl.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Free_Forbidden() // AC-030-5
    {
        var ex = await Assert.ThrowsAsync<DocumentForbiddenException>(() => Run(false, Pdf()));

        Assert.Equal("Sign requires Pro.", ex.Message);
    }

    [Fact]
    public async Task TwoFiles_ValidationOnFile()
    {
        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => Run(true, Pdf(), Pdf()));

        Assert.Equal("file", ex.Field);
    }

    [Fact]
    public async Task NoFiles_ValidationOnFile()
    {
        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => Run(true));

        Assert.Equal("file", ex.Field);
    }

    [Fact]
    public async Task Docx_ValidationOnFile() // D-40: PDF only
    {
        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => Run(true, Pdf(name: "letter.docx")));

        Assert.Equal("file", ex.Field);
    }

    [Fact]
    public async Task OverLimit_TransferSizeExceeded() // EC-030-5
    {
        await Assert.ThrowsAsync<TransferSizeExceededException>(() => Run(true, Pdf(size: StubSignPlan.DefaultLimits().MaxTransferSize + 1)));
    }
}
