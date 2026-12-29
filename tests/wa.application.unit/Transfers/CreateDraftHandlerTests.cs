using Microsoft.Extensions.Logging;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Telemetry;

namespace wa.application.unit.Transfers;

// T-001-05: the handler is the only business logic behind POST /api/v1/transfers/draft (TA-4.2a). Free guest limits are resolved via ILimitsProvider — never literals — and the whole selection is checked against MAX_TRANSFER_SIZE + per-file MAX_SINGLE_FILE before minting one staging SAS per file. Throws TransferSizeExceededException when oversized; upload_started emits exactly once on success.
public class CreateDraftHandlerTests
{
    private const long FreeMax = 5_368_709_120L; // Part-2 free-plan limit (T-052-04), mirrored so the test is self-contained.

    private static LimitsRecord FreeLimits() => new()
    {
        MaxTransferSize = FreeMax,
        MaxSingleFile = FreeMax,
    };

    [Fact]
    public async Task Handle_ValidSelection_ReturnsResultWithOneSasPerFileAndDistinctFileIds()
    {
        var f = CreateFixture(FreeLimits());
        var files = new[]
        {
            new CreateDraftFile { Name = "a.txt", SizeBytes = 100 },
            new CreateDraftFile { Name = "b.png", SizeBytes = 200 },
            new CreateDraftFile { Name = "c.mp4", SizeBytes = FreeMax - 300 }, // at-limit total still passes (see boundary test).
        };

        var result = await f.Handler.Handle(new CreateDraftCommand(files), CancellationToken.None);

        Assert.Equal(7200, result.ExpiresInSec); // TA-3.6's 2 h draft-upload TTL — constant, not a plan limit.
        Assert.Equal(files.Length, result.Files.Count);
        Assert.Equal(result.Files.Count, result.Files.Select(x => x.FileId).Distinct().Count()); // one mint per file, all distinct (FR: fresh fileId per staged file).
        Assert.Equal(files.Length, f.Minter.Mints.Count);
        foreach (var (mintDraft, _) in f.Minter.Mints)
            Assert.Equal(result.DraftId.ToString("n"), mintDraft); // every mint is addressed to the same draft.
    }

    [Fact]
    public async Task Handle_TotalExceedsMaxTransferSize_ThrowsWithBothNumbers() // TA-4.1.3 TRANSFER_SIZE_EXCEEDED path — endpoint maps exception → 422.
    {
        var f = CreateFixture(FreeLimits());

        var ex = await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([
                new CreateDraftFile { Name = "big.mp4", SizeBytes = FreeMax },
                new CreateDraftFile { Name = "one-byte.bin", SizeBytes = 1 }]), CancellationToken.None)); // total = MaxTransferSize + 1.

        Assert.Equal(FreeMax + 1, ex.TotalBytes);
        Assert.Equal(FreeMax, ex.MaxTransferSize);
        Assert.Equal(0, ex.SingleFileBytes); // total violation — no single-file bytes carried.
        Assert.Contains("5.0 GB", ex.Message); // both numbers present in the details (AC-007-1).
    }

    [Fact]
    public async Task Handle_SingleFileExceedsMaxSingleFile_Throws()
    {
        var f = CreateFixture(FreeLimits());

        var ex = await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([
                new CreateDraftFile { Name = "huge.bin", SizeBytes = FreeMax + 1 }]), CancellationToken.None)); // total also exceeds, but the per-file check is what this pins.

        Assert.Equal(FreeMax + 1, ex.SingleFileBytes);
        Assert.Equal(FreeMax, ex.MaxSingleFile);
        Assert.Contains("File size", ex.Message); // single-file violation wording.
    }

    [Fact]
    public async Task Handle_SingleFileOver_TotalFits_ThrowsSingleFileViolation() // true per-file violation: MaxSingleFile < MaxTransferSize.
    {
        var f = CreateFixture(new LimitsRecord { MaxTransferSize = 5000, MaxSingleFile = 1000 });

        var ex = await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([
                new CreateDraftFile { Name = "a.bin", SizeBytes = 600 },
                new CreateDraftFile { Name = "b.bin", SizeBytes = 1001 }]), CancellationToken.None)); // total = 1601 < 5000, but b.bin > 1000.

        Assert.Equal(1001, ex.SingleFileBytes);
        Assert.Equal(1000, ex.MaxSingleFile);
        Assert.Equal(1601, ex.TotalBytes); // total is carried for context even when the single-file check fires.
    }

    [Fact]
    public async Task Handle_TotalExactlyAtLimit_ReturnsResult() // boundary: strict > — exactly at the limit passes (unit-pinned).
    {
        var f = CreateFixture(FreeLimits());

        var result = await f.Handler.Handle(new CreateDraftCommand([
            new CreateDraftFile { Name = "half.bin", SizeBytes = FreeMax / 2 },
            new CreateDraftFile { Name = "rest.bin", SizeBytes = FreeMax - (FreeMax / 2) }]), // total == MaxTransferSize exactly.
            CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task Handle_Success_EmitsUploadStartedExactlyOnce() // TA-10.2 closed name — the only event this use case emits.
    {
        var f = CreateFixture(FreeLimits());

        await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }]), CancellationToken.None);

        Assert.Single(f.Logger.Entries, e => e.RenderedText == "upload_started personal"); // template "upload_started {attribution}"; a stub session has no workspace
    }

    [Fact]
    public async Task Handle_Oversized_DoesNotEmitUploadStarted() // no half-emitted event when the selection is rejected.
    {
        var f = CreateFixture(FreeLimits());

        await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "big.bin", SizeBytes = FreeMax + 1 }]), CancellationToken.None));

        Assert.DoesNotContain(f.Logger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.UploadStarted));
    }

    [Fact]
    public async Task Handle_ProUserPlan_UsesProPerTransferLimits() // FR-020-1: limits come from PlanContext, not the guest plan.
    {
        const long proMax = FreeMax * 4;
        var f = CreateFixture(new LimitsRecord { MaxTransferSize = proMax, MaxSingleFile = proMax }, "pro");

        var result = await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "big.bin", SizeBytes = FreeMax + 1 }]), CancellationToken.None); // over Free, within Pro.

        Assert.Single(result.Files);
    }

    [Fact]
    public async Task Handle_GuestPlan_StillRejectsOverFreeLimits() // guests resolve to Free through the accessor.
    {
        var f = CreateFixture(FreeLimits(), ILimitsProvider.GuestPlanCode);

        await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "big.bin", SizeBytes = FreeMax + 1 }]), CancellationToken.None));
    }


    // US-064-05 choice 2: optional draftId joins an existing draft.
    [Fact]
    public async Task Handle_WithDraftId_MintsNewFileIdsIntoThatDraft()
    {
        var f = CreateFixture(FreeLimits());
        var draftId = Guid.NewGuid();

        var result = await f.Handler.Handle(new CreateDraftCommand(
            [new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }, new CreateDraftFile { Name = "b.txt", SizeBytes = 2 }], draftId.ToString("n")), CancellationToken.None);

        Assert.Equal(draftId, result.DraftId);
        Assert.Equal(2, result.Files.Select(x => x.FileId).Distinct().Count());
        Assert.All(f.Minter.Mints, m => Assert.Equal(draftId.ToString("n"), m.DraftId));
        Assert.DoesNotContain(f.Minter.Mints, m => m.FileId == draftId.ToString("n"));
    }

    [Fact]
    public async Task Handle_WithDraftId_EmitsNoUploadStarted()
    {
        var f = CreateFixture(FreeLimits());

        await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }], Guid.NewGuid().ToString("n")), CancellationToken.None);

        Assert.DoesNotContain(f.Logger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.UploadStarted));
    }

    [Fact]
    public async Task Handle_WithDraftId_ChecksLimitsOfListedFiles()
    {
        var f = CreateFixture(FreeLimits());

        await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "big.bin", SizeBytes = FreeMax + 1 }], Guid.NewGuid().ToString("n")), CancellationToken.None));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    [InlineData("00000000000000000000000000000000")]
    public async Task Handle_WithUnreadableDraftId_ThrowsValidation(string draftId)
    {
        var f = CreateFixture(FreeLimits());

        await Assert.ThrowsAsync<TransferValidationException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }], draftId), CancellationToken.None));

        Assert.Empty(f.Minter.Mints);
    }

    [Fact]
    public async Task Handle_WithDraftIdInWireForm_Parses()
    {
        var f = CreateFixture(FreeLimits());
        var draftId = Guid.NewGuid();

        var result = await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }], draftId.ToString("n")), CancellationToken.None);

        Assert.Equal(draftId, result.DraftId);
    }

    // ---- US-040-04 (FR-040-8, AC-040-5): workspace → org → personal limits ----

    private static readonly SendingWorkspace General = new(Guid.NewGuid(), "General");

    [Fact]
    public async Task Handle_OrgMember_UsesOrgLimits_AllowsWhatPersonalRejects() // AC-040-5, US AC1
    {
        var f = CreateFixture(FreeLimits(), accessor: new OrgPlanContext(FreeLimits(), new LimitsRecord { MaxTransferSize = FreeMax * 20, MaxSingleFile = FreeMax * 20 }, General));

        var result = await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "big.bin", SizeBytes = FreeMax * 10 }]), CancellationToken.None);

        Assert.Single(result.Files);
    }

    [Fact]
    public async Task Handle_PersonalFlag_UsesPersonalLimits_Rejects() // US AC2
    {
        var f = CreateFixture(FreeLimits(), accessor: new OrgPlanContext(FreeLimits(), new LimitsRecord { MaxTransferSize = FreeMax * 20, MaxSingleFile = FreeMax * 20 }, General));

        await Assert.ThrowsAsync<TransferSizeExceededException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "big.bin", SizeBytes = FreeMax * 10 }], Personal: true), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_OrgMember_UploadStartedAttributionOrg()
    {
        var f = CreateFixture(FreeLimits(), accessor: new OrgPlanContext(FreeLimits(), FreeLimits(), General));

        await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }]), CancellationToken.None);

        Assert.Single(f.Logger.Entries, e => e.RenderedText == "upload_started org");
    }

    [Fact]
    public async Task Handle_WorkspaceSendsDisabled_Throws_NoMint() // US-043-02 (EC-043-5)
    {
        var f = CreateFixture(FreeLimits(), accessor: new OrgPlanContext(FreeLimits(), FreeLimits(), General, sendsDisabled: true));

        await Assert.ThrowsAsync<WorkspaceDisabledException>(async () =>
            await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }]), CancellationToken.None));

        Assert.Empty(f.Minter.Mints);
    }

    [Fact]
    public async Task Handle_PersonalFlag_WithDisabledWorkspace_Passes() // US-043-02: own plan untouched
    {
        var f = CreateFixture(FreeLimits(), accessor: new OrgPlanContext(FreeLimits(), FreeLimits(), General, sendsDisabled: true));

        await f.Handler.Handle(new CreateDraftCommand([new CreateDraftFile { Name = "a.txt", SizeBytes = 1 }], Personal: true), CancellationToken.None);

        Assert.Single(f.Minter.Mints);
    }

    private sealed class OrgPlanContext(LimitsRecord personal, LimitsRecord org, SendingWorkspace? workspace, bool sendsDisabled = false) : IPlanContextAccessor
    {
        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext("free", personal, new PlanFeatures()));

        public Task<SendingWorkspace?> GetSendingWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(workspace);

        public Task<PlanContext> GetForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext(workspaceId is null ? "free" : "business", workspaceId is null ? personal : org, new PlanFeatures()) { SendsDisabled = workspaceId is not null && sendsDisabled });
    }

    private sealed record Fixture(CreateDraftHandler Handler, StubMinter Minter, RecordingLogger Logger);

    private static Fixture CreateFixture(LimitsRecord limits, string planCode = "free", IPlanContextAccessor? accessor = null)
    {
        var logger = new RecordingLogger();
        var minter = new StubMinter();
        // Real reporter over the recording logger — PII slots + closed-name gate are exercised for real.
        var handler = new CreateDraftHandler(
            accessor ?? new StubLimitsProvider(limits, planCode),
            minter,
            new WaTelemetryReporter(logger, System.Text.Encoding.UTF8.GetBytes("test-key")),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CreateDraftHandler>.Instance);
        return new Fixture(handler, minter, logger);
    }

    private sealed class StubLimitsProvider(LimitsRecord limits, string planCode = "free") : IPlanContextAccessor
    {
        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext(planCode, limits, new PlanFeatures())); // FR-020-1: the accessor resolves guests to Free, signed-in users to their plan.
    }

    /// <summary>Deterministic mint — one URL per (draftId,fileId) so distinct-fileId assertions hold without a live account.</summary>
    private sealed class StubMinter : IBlobSasMinter
    {
        public List<(string DraftId, string FileId)> Mints { get; } = [];

        public Uri MintDraftUpload(string draftId, string fileId)
        {
            Mints.Add((draftId, fileId));
            return new Uri($"http://staging/{draftId}/f/{fileId}?sv=2024&sp=cwr");
        }

        // T-003-06: the interface gained the 3-arg recipient mint — unused by CreateDraft (endpoint 1), kept for completeness.
        public Uri MintRecipientFile(string transferId, string fileId, string respContentDisposition)
            => new Uri($"http://transfers/{transferId}/files/{fileId}?sv=2024&sp=r&rs-content-disposition={Uri.EscapeDataString(respContentDisposition)}");

        // T-004-01: the interface gained the zip mint — unused by CreateDraft (endpoint 1), kept for completeness.
        public Uri MintRecipientZip(string transferId)
            => new Uri($"http://transfers/{transferId}/all.zip?sv=2024&sp=r");
    }

    /// <summary>Records the exact rendered text M.E.L hands to a logger — enough to assert the closed event name without a full pipeline (T-056 owns template shape).</summary>
    private sealed class RecordingLogger : ILogger<WaTelemetryReporter>
    {
        public record Entry(string RenderedText, object?[] Args);

        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        // Every extension overload funnels into the params overload — one place to record.
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Record(state?.ToString() ?? string.Empty);
        public void Log(LogLevel logLevel, EventId eventId, string? message, Exception? exception, params object?[] args) => Record(message ?? string.Empty);

        private void Record(string renderedText) => Entries.Add(new Entry(renderedText, []));
    }
}
