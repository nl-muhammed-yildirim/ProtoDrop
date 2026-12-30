using wa.application.Limits;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>Hand-rolled stubs for the US-030-01 handler tests.</summary>
internal sealed class StubDocumentStore(params bool[] existsAnswers) : IDocumentStore
{
    private int _next;
    public List<(Document Document, BlobRef Blob, IReadOnlyList<DocumentRecipient> Recipients)> Added { get; } = [];
    public int ExistsCalls { get; private set; }
    public bool ThrowOnAdd { get; set; }
    public DocumentWithRecipients? Found { get; set; }
    public SignOutcome NextSign { get; set; } = new(SignOutcomeKind.Signed, null);
    public List<SignAttempt> SignAttempts { get; } = [];
    public DeclineOutcome NextDecline { get; set; } = DeclineOutcome.Declined;
    public List<DeclineAttempt> DeclineAttempts { get; } = [];

    public Task<DeclineOutcome> TryDeclineAsync(DeclineAttempt attempt, CancellationToken ct)
    {
        DeclineAttempts.Add(attempt);
        return Task.FromResult(NextDecline);
    }

    public List<MyDocumentRow> OwnedRows { get; } = [];
    public Guid? LastOwnerId { get; private set; }
    public DateTime? LastAfterUtc { get; private set; }
    public Guid? LastAfterId { get; private set; }
    public int LastTake { get; private set; }
    public int ListCalls { get; private set; }

    public Task<IReadOnlyList<MyDocumentRow>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct)
    {
        ListCalls++;
        LastOwnerId = ownerId;
        LastAfterUtc = afterUtc;
        LastAfterId = afterIdExcluded;
        LastTake = take;
        return Task.FromResult<IReadOnlyList<MyDocumentRow>>(OwnedRows.Take(take).ToList());
    }

    public VoidOutcome NextVoid { get; set; } = VoidOutcome.Voided;
    public List<VoidAttempt> VoidAttempts { get; } = [];

    public Task<VoidOutcome> TryVoidAsync(VoidAttempt attempt, CancellationToken ct)
    {
        VoidAttempts.Add(attempt);
        return Task.FromResult(NextVoid);
    }

    public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
    {
        ExistsCalls++;
        var answer = _next < existsAnswers.Length && existsAnswers[_next];
        _next++;
        return Task.FromResult(answer);
    }

    public Task AddAsync(Document document, BlobRef blobRef, IReadOnlyList<DocumentRecipient> recipients, CancellationToken ct)
    {
        if (ThrowOnAdd) throw new InvalidOperationException("save failed");
        Added.Add((document, blobRef, recipients));
        return Task.CompletedTask;
    }

    public Task<DocumentWithRecipients?> FindByLinkIdAsync(string linkId, CancellationToken ct) =>
        Task.FromResult(Found is not null && Found.Document.LinkId == linkId ? Found : null);

    public Dictionary<Guid, byte> SignMethods { get; } = [];

    public Task<IReadOnlyDictionary<Guid, byte>> ListSignMethodsAsync(Guid documentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, byte>>(SignMethods);

    public async Task<SignOutcome> TrySignAsync(SignAttempt attempt, Func<CancellationToken, Task> writeBlob, CancellationToken ct)
    {
        SignAttempts.Add(attempt);
        if (NextSign.Kind == SignOutcomeKind.Signed) await writeBlob(ct);
        return NextSign.Kind == SignOutcomeKind.Signed ? new SignOutcome(SignOutcomeKind.Signed, attempt.NowUtc, NextSign.Completed) : NextSign;
    }
}

internal sealed class StubDocumentAuditStore : IDocumentAuditStore
{
    public List<AuditEntry> Entries { get; } = [];
    public List<(AuditEntry Entry, Guid? RecipientId)> ViewCalls { get; } = [];
    public bool ViewAnswer { get; set; } = true;

    public Task<bool> TryAddViewAsync(AuditEntry viewed, Guid? recipientId, CancellationToken ct)
    {
        ViewCalls.Add((viewed, recipientId));
        return Task.FromResult(ViewAnswer);
    }

    // Insertion order on purpose: the handler's sort is what the tests check.
    public Task<IReadOnlyList<AuditEntry>> ListByDocumentAsync(Guid documentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>(Entries.Where(e => e.DocumentId == documentId).ToList());
}

internal sealed class StubDocumentSignerEmailStore : IDocumentSignerEmailStore
{
    public DocumentSignerEmailContext? Context { get; set; }
    public int Calls { get; private set; }

    public Task<DocumentSignerEmailContext?> GetAsync(Guid documentId, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(Context);
    }
}

internal sealed class StubSignPlan(bool sign, LimitsRecord? limits = null) : IPlanContextAccessor
{
    public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new PlanContext(sign ? "pro" : "free", limits ?? DefaultLimits(), new PlanFeatures { Sign = sign }));

    public static LimitsRecord DefaultLimits() => new() { MaxTransferSize = 10_000, MaxSingleFile = 10_000, MaxEmails = 3, StorageQuota = 1L << 40 };
}

internal sealed class RecordingFinalTrigger : IDocumentFinalTrigger
{
    public List<Guid> Fired { get; } = [];

    public void Fire(Guid documentId) => Fired.Add(documentId);
}
