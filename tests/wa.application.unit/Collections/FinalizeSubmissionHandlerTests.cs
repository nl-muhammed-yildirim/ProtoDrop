using System.Text.Json;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-026-01 (TA-4.2 #29): AC-026-1 entry + files, AC-026-2 two entries, EC-026-2 closed race, owner-limit re-check, sender normalization, event and telemetry.</summary>
public class FinalizeSubmissionHandlerTests
{
    private const string Link = "abcd2345";
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TwoFiles_CopiedToCollectionsPath_EntryReceived_AC026_1()
    {
        var f = new Fixture();
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        var b = F("b.txt", 5);
        f.Blobs.Seed(draft, a, 3);
        f.Blobs.Seed(draft, b, 5);

        var r = await f.Run(draft, "Bo", "Bo@Example.COM", a, b);

        Assert.NotNull(r);
        var entry = Assert.Single(f.Store.Entries);
        Assert.Equal(r.EntryId, entry.Id);
        Assert.Equal(f.Collection.Id, entry.CollectionId);
        Assert.Equal(CollectionEntryStatus.Received, entry.Status);
        Assert.Equal(2, entry.FileCount);
        Assert.Equal(8, entry.SizeBytes);
        Assert.Equal(Now.UtcDateTime, entry.CreatedAtUtc);
        Assert.Equal("Ana", r.CollectorName);

        Assert.Equal(
            [(BlobPaths.StagingFile(draft, a.FileId), BlobPaths.CollectionEntryFile(f.Collection.Id, entry.Id, a.FileId)),
             (BlobPaths.StagingFile(draft, b.FileId), BlobPaths.CollectionEntryFile(f.Collection.Id, entry.Id, b.FileId))],
            f.Blobs.Copies);

        Assert.Equal(2, f.Store.FileItems.Count);
        Assert.All(f.Store.FileItems, fi =>
        {
            Assert.Null(fi.TransferId);
            Assert.Equal(entry.Id, fi.CollectionEntryId);
            Assert.True(fi.HasSingleParent);
        });
        Assert.Equal([a.FileId, b.FileId], f.Store.FileItems.Select(x => x.Id));
        Assert.Equal([0, 1], f.Store.FileItems.Select(x => x.SortOrder));
        Assert.All(f.Store.BlobRefs, br =>
        {
            Assert.Equal(1, br.RefCount);
            Assert.StartsWith($"collections/{f.Collection.Id:N}/entries/{entry.Id:N}/files/", br.BlobPath);
        });
        Assert.Equal(f.Store.BlobRefs.Select(x => x.Id), f.Store.FileItems.Select(x => x.BlobRefId));
    }

    [Fact]
    public async Task TwoFinalizes_TwoDistinctEntries_AC026_2()
    {
        var f = new Fixture();
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var a = F("a.txt", 1);
        var b = F("a.txt", 1);
        f.Blobs.Seed(d1, a, 1);
        f.Blobs.Seed(d2, b, 1);

        var r1 = await f.Run(d1, "Bo", null, a);
        var r2 = await f.Run(d2, "Bo", null, b);

        Assert.NotNull(r1);
        Assert.NotNull(r2);
        Assert.NotEqual(r1.EntryId, r2.EntryId);
        Assert.Equal(2, f.Store.Entries.Count);
    }

    [Fact]
    public async Task SamePersonTwice_IndependentFilesAndStatus_US026_03()
    {
        var f = new Fixture();
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var a = F("a.txt", 1);
        var b = F("b.txt", 2);
        f.Blobs.Seed(d1, a, 1);
        f.Blobs.Seed(d2, b, 2);

        var r1 = await f.Run(d1, "Bo", "bo@example.com", a);
        f.Collection.Status = CollectionStatus.Closed; // EC-026-2: closed between the two submissions
        var r2 = await f.Run(d2, "Bo", "bo@example.com", b);

        Assert.NotNull(r1);
        Assert.NotNull(r2);
        Assert.Equal(2, f.Store.Entries.Count);
        Assert.All(f.Store.Entries, e =>
        {
            Assert.Equal("Bo", e.SenderName);
            Assert.Equal("bo@example.com", e.SenderEmail);
        });
        Assert.Equal(CollectionEntryStatus.Received, r1.Status);
        Assert.Equal(CollectionEntryStatus.Declined, r2.Status);
        Assert.Equal(CollectionEntryStatus.Received, f.Store.Entries[0].Status);
        Assert.Equal((1, 1L), (f.Store.Entries[0].FileCount, f.Store.Entries[0].SizeBytes));
        Assert.Equal((1, 2L), (f.Store.Entries[1].FileCount, f.Store.Entries[1].SizeBytes));
        Assert.Equal(r1.EntryId, f.Store.FileItems.Single(x => x.Id == a.FileId).CollectionEntryId);
        Assert.Equal(r2.EntryId, f.Store.FileItems.Single(x => x.Id == b.FileId).CollectionEntryId);
        Assert.Equal(
            [(BlobPaths.StagingFile(d1, a.FileId), BlobPaths.CollectionEntryFile(f.Collection.Id, r1.EntryId, a.FileId)),
             (BlobPaths.StagingFile(d2, b.FileId), BlobPaths.CollectionEntryFile(f.Collection.Id, r2.EntryId, b.FileId))],
            f.Blobs.Copies);
        Assert.Equal([r1.EntryId.ToString("n"), r2.EntryId.ToString("n")], f.Events.Published.Select(e => e.PartitionKey));
    }

    [Fact]
    public async Task TwoSubmissions_EachAtOwnerLimit_BothAccepted_FR026_4()
    {
        var f = new Fixture(new LimitsRecord { MaxTransferSize = 5, MaxSingleFile = 5, StorageQuota = 1_000_000 });
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var a = F("a.bin", 5);
        var b = F("b.bin", 5);
        f.Blobs.Seed(d1, a, 5);
        f.Blobs.Seed(d2, b, 5);

        var r1 = await f.Run(d1, "Bo", null, a);
        var r2 = await f.Run(d2, "Bo", null, b); // the 10 B total is over the limit, which is per submission

        Assert.NotNull(r1);
        Assert.NotNull(r2);
        Assert.Equal(2, f.Store.Entries.Count);
        Assert.All(f.Store.Entries, e => Assert.Equal(5, e.SizeBytes));
    }

    [Fact]
    public async Task SizeMismatch_Throws_NothingSaved()
    {
        var f = new Fixture();
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 4); // staged blob is 4 bytes, declared 3

        await Assert.ThrowsAsync<BlobSizeMismatchException>(() => f.Run(draft, null, null, a));

        Assert.Empty(f.Store.Entries);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task SizeMismatchOnSecondFile_DeletesTheFirstCopy_AndTheMismatchedOne()
    {
        var f = new Fixture();
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        var b = F("b.txt", 3);
        f.Blobs.Seed(draft, a, 3);
        f.Blobs.Seed(draft, b, 9);

        await Assert.ThrowsAsync<BlobSizeMismatchException>(() => f.Run(draft, null, null, a, b));

        Assert.Equal(2, f.Blobs.Copies.Count);
        Assert.Equal(f.Blobs.Copies.Select(c => c.Destination).Order(), f.Blobs.Deleted.Order());
        Assert.Empty(f.Store.Entries);
    }

    [Fact]
    public async Task CleanupDeleteFails_OriginalErrorStillSurfaces()
    {
        var f = new Fixture();
        f.Blobs.ThrowOnDelete = true;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 9);

        await Assert.ThrowsAsync<BlobSizeMismatchException>(() => f.Run(draft, null, null, a));
    }

    [Fact]
    public async Task FullCollection_ThrowsBeforeAnyBlobCopy() // D-37
    {
        var f = new Fixture();
        f.Store.EntryCount = Collection.MaxEntries;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        f.Blobs.Seed(draft, a, 1);

        await Assert.ThrowsAsync<CollectionFullException>(() => f.Run(draft, null, null, a));

        Assert.Empty(f.Blobs.Copies);
        Assert.Empty(f.Store.Entries);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task LastSlot_Saved_PassesMaxEntries() // D-37
    {
        var f = new Fixture();
        f.Store.EntryCount = Collection.MaxEntries - 1;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        f.Blobs.Seed(draft, a, 1);

        var r = await f.Run(draft, null, null, a);

        Assert.NotNull(r);
        Assert.Single(f.Store.Entries);
        Assert.Equal(Collection.MaxEntries, f.Store.LastMaxEntries);
    }

    [Fact]
    public async Task SaveRefusedAtCap_RaceLost_CopiesDeleted_NoEvent() // D-37
    {
        var f = new Fixture();
        f.Store.SaveReturns = false;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        var b = F("b.txt", 1);
        f.Blobs.Seed(draft, a, 1);
        f.Blobs.Seed(draft, b, 1);

        await Assert.ThrowsAsync<CollectionFullException>(() => f.Run(draft, null, null, a, b));

        Assert.Equal(2, f.Blobs.Copies.Count);
        Assert.Equal(f.Blobs.Copies.Select(c => c.Destination).Order(), f.Blobs.Deleted.Order());
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task SaveFails_AllCopiedPathsDeleted_ErrorRethrown()
    {
        var f = new Fixture();
        f.Store.ThrowOnSave = true;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        var b = F("b.txt", 1);
        f.Blobs.Seed(draft, a, 1);
        f.Blobs.Seed(draft, b, 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run(draft, null, null, a, b));

        Assert.Equal(f.Blobs.Copies.Select(c => c.Destination).Order(), f.Blobs.Deleted.Order());
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task TotalOverOwnerLimit_Throws_NothingCopied()
    {
        var f = new Fixture(new LimitsRecord { MaxTransferSize = 5, MaxSingleFile = 5, StorageQuota = 1_000_000 });
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        var b = F("b.txt", 3);

        await Assert.ThrowsAsync<TransferSizeExceededException>(() => f.Run(draft, null, null, a, b));

        Assert.Empty(f.Blobs.Copies);
        Assert.Empty(f.Store.Entries);
    }

    [Fact]
    public async Task ZeroFiles_RequireFiles_IsValidationOnFiles()
    {
        var f = new Fixture();

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(Guid.NewGuid(), null, null));

        Assert.Equal("files", ex.Field);
        Assert.Empty(f.Store.Entries);
    }

    [Fact]
    public async Task ZeroFiles_FilesNotRequired_StoresEmptyEntry()
    {
        var f = new Fixture();
        f.Collection.RequireFiles = false;

        var r = await f.Run(Guid.NewGuid(), "Bo", null);

        Assert.NotNull(r);
        Assert.Equal(0, r.FileCount);
        Assert.Equal(0, Assert.Single(f.Store.Entries).FileCount);
        Assert.Empty(f.Store.FileItems);
    }

    [Fact]
    public async Task ClosedByFinalize_EntryDeclined_EC026_2()
    {
        var f = new Fixture();
        f.Collection.Status = CollectionStatus.Closed;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        f.Blobs.Seed(draft, a, 1);

        var r = await f.Run(draft, "Bo", null, a);

        Assert.NotNull(r);
        Assert.Equal(CollectionEntryStatus.Declined, r.Status);
        Assert.Equal(CollectionEntryStatus.Declined, Assert.Single(f.Store.Entries).Status);
    }

    [Fact]
    public async Task ClosesDuringCopy_EntryDeclined_EC028_3()
    {
        var f = new Fixture();
        f.Collection.Status = CollectionStatus.PastDue;
        f.Store.LaterTarget = new SubmissionTarget(
            new Collection { Id = f.Collection.Id, OwnerAppUserId = f.Collection.OwnerAppUserId, Title = f.Collection.Title, LinkId = Link, RequireFiles = true, Status = CollectionStatus.Closed },
            "Ana");
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        f.Blobs.Seed(draft, a, 1);

        var r = await f.Run(draft, "Bo", null, a);

        Assert.NotNull(r);
        Assert.Equal(CollectionEntryStatus.Declined, r.Status);
        Assert.Equal(CollectionEntryStatus.Declined, Assert.Single(f.Store.Entries).Status);
        Assert.Single(f.Store.FileItems);
        Assert.Single(f.Blobs.Copies);
    }

    [Fact]
    public async Task PastDue_LateSubmission_ReceivedAndDueUntouched_US028_02()
    {
        var f = new Fixture();
        f.Collection.Status = CollectionStatus.PastDue;
        var due = Now.AddDays(-3).UtcDateTime;
        f.Collection.DueAtUtc = due;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        f.Blobs.Seed(draft, a, 1);

        var r = await f.Run(draft, "Bo", null, a);

        Assert.NotNull(r);
        Assert.Equal(CollectionEntryStatus.Received, r.Status);
        var entry = Assert.Single(f.Store.Entries);
        Assert.Equal(CollectionEntryStatus.Received, entry.Status);
        Assert.True(wa.domain.Collections.CollectionLifecycle.IsLate(entry.CreatedAtUtc, due));
        Assert.Equal(due, f.Collection.DueAtUtc);
        Assert.Equal(CollectionStatus.PastDue, f.Collection.Status);
    }

    [Fact]
    public async Task PastDue_EntryReceived_AC026_5()
    {
        var f = new Fixture();
        f.Collection.Status = CollectionStatus.PastDue;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 1);
        f.Blobs.Seed(draft, a, 1);

        var r = await f.Run(draft, "Bo", null, a);

        Assert.NotNull(r);
        Assert.Equal(CollectionEntryStatus.Received, r.Status);
    }

    [Fact]
    public async Task Sender_TrimmedBlankToNull_EmailLowercased()
    {
        var f = new Fixture();
        f.Collection.RequireFiles = false;

        await f.Run(Guid.NewGuid(), "  Bo  ", "  Bo@Example.COM ");
        await f.Run(Guid.NewGuid(), "   ", "");

        Assert.Equal("Bo", f.Store.Entries[0].SenderName);
        Assert.Equal("bo@example.com", f.Store.Entries[0].SenderEmail);
        Assert.Null(f.Store.Entries[1].SenderName);
        Assert.Null(f.Store.Entries[1].SenderEmail);
    }

    [Fact]
    public async Task NameOverMax_IsValidationOnSenderName_NameAtMaxAccepted()
    {
        var f = new Fixture();
        f.Collection.RequireFiles = false;

        await f.Run(Guid.NewGuid(), new string('n', CollectionEntry.SenderNameMaxLength), null);
        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(Guid.NewGuid(), new string('n', CollectionEntry.SenderNameMaxLength + 1), null));

        Assert.Equal("senderName", ex.Field);
        Assert.Single(f.Store.Entries);
    }

    [Fact]
    public async Task EmailOverMax_IsValidationOnSenderEmail()
    {
        var f = new Fixture();
        f.Collection.RequireFiles = false;

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(Guid.NewGuid(), null, new string('e', CollectionEntry.SenderEmailMaxLength + 1)));

        Assert.Equal("senderEmail", ex.Field);
    }

    [Fact]
    public async Task Publishes_EntryCreated_ExactPayloadKeys_AndLogsCollectionSubmittedOnce()
    {
        var f = new Fixture();
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        a.Retries = 2;
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, "Bo", "bo@example.com", a);

        Assert.NotNull(r);
        var envelope = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.CollectionEntryCreated, envelope.Type);
        Assert.Equal(r.EntryId.ToString("n"), envelope.PartitionKey);
        Assert.Equal(Now.UtcDateTime, envelope.OccurredAtUtc);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(
            ["collectionId", "entryId", "fileCount", "senderEmail", "sizeBytes"],
            doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal("bo@example.com", doc.RootElement.GetProperty("senderEmail").GetString());

        var log = Assert.Single(f.Logger.Entries);
        Assert.StartsWith("collection_submitted", log.RenderedText);
        Assert.Equal(3L, log.Args[0]);
        Assert.Equal(2, log.Args[2]);
    }

    [Fact]
    public async Task NameAndEmailRequired_ValidEmail_StoresBoth_US026_02_AC1()
    {
        var f = new Fixture();
        f.Collection.RequireName = true;
        f.Collection.RequireEmail = true;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, "Bo", " Bo@Example.COM ", a);

        Assert.NotNull(r);
        var entry = Assert.Single(f.Store.Entries);
        Assert.Equal("Bo", entry.SenderName);
        Assert.Equal("bo@example.com", entry.SenderEmail);
        var envelope = Assert.Single(f.Events.Published);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal("bo@example.com", doc.RootElement.GetProperty("senderEmail").GetString());
    }

    [Fact]
    public async Task OnlyNameRequired_NoEmail_StoredWithNullEmail_PayloadSenderEmailNull_US026_02_AC2_EC026_1()
    {
        var f = new Fixture();
        f.Collection.RequireName = true;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, "Bo", null, a);

        Assert.NotNull(r);
        var entry = Assert.Single(f.Store.Entries);
        Assert.Null(entry.SenderEmail);
        var envelope = Assert.Single(f.Events.Published);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("senderEmail").ValueKind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task NameRequired_MissingOrBlank_IsValidationOnSenderName_NothingCopied(string? name)
    {
        var f = new Fixture();
        f.Collection.RequireName = true;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(draft, name, null, a));

        Assert.Equal("senderName", ex.Field);
        Assert.Empty(f.Store.Entries);
        Assert.Empty(f.Blobs.Copies);
    }

    [Fact]
    public async Task NameNotRequired_Blank_StoredNull_AnonymousAtRender()
    {
        var f = new Fixture();
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, "  ", null, a);

        Assert.NotNull(r);
        Assert.Null(Assert.Single(f.Store.Entries).SenderName);
    }

    [Fact]
    public async Task EmailRequired_Missing_IsValidationOnSenderEmail()
    {
        var f = new Fixture();
        f.Collection.RequireEmail = true;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(draft, "Bo", "  ", a));

        Assert.Equal("senderEmail", ex.Field);
        Assert.Empty(f.Store.Entries);
        Assert.Empty(f.Blobs.Copies);
    }

    [Theory]
    [InlineData("not-an-email", true)]
    [InlineData("bo@", true)]
    [InlineData("Bo <bo@x.com>", true)]
    [InlineData("not-an-email", false)]
    [InlineData("bo@", false)]
    [InlineData("Bo <bo@x.com>", false)]
    public async Task EmailInvalid_IsValidationOnSenderEmail_EC026_5(string email, bool required)
    {
        var f = new Fixture();
        f.Collection.RequireEmail = required;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(draft, "Bo", email, a));

        Assert.Equal("senderEmail", ex.Field);
        Assert.Empty(f.Store.Entries);
        Assert.Empty(f.Blobs.Copies);
    }

    [Fact]
    public async Task FilesRequiredCheckedBeforeName()
    {
        var f = new Fixture();
        f.Collection.RequireName = true;

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => f.Run(Guid.NewGuid(), null, null));

        Assert.Equal("files", ex.Field);
    }

    [Fact]
    public async Task NoCollectorName_EntryStored_ResultNameNull() // US-068-03 (AC-068-3.3)
    {
        var f = new Fixture();
        f.Store.Target = new SubmissionTarget(f.Collection, null);
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, "Bo", "bo@example.com", a);

        Assert.NotNull(r);
        var entry = Assert.Single(f.Store.Entries);
        Assert.Equal(CollectionEntryStatus.Received, entry.Status);
        Assert.Null(r.CollectorName);
    }

    [Fact]
    public async Task CollectorName_NotInEventOrTelemetry_EC068_3_1()
    {
        var f = new Fixture();
        f.Store.Target = new SubmissionTarget(f.Collection, "Zelda Quill");
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, "Bo", "bo@example.com", a);

        Assert.NotNull(r);
        Assert.Equal("Zelda Quill", r.CollectorName);
        Assert.NotEmpty(f.Events.Published);
        Assert.All(f.Events.Published, e => Assert.DoesNotContain("Zelda", JsonSerializer.Serialize(e.Payload)));
        Assert.All(f.Logger.Entries, e =>
        {
            Assert.DoesNotContain("Zelda", e.RenderedText);
            Assert.DoesNotContain(e.Args, x => x?.ToString()?.Contains("Zelda") == true);
        });
    }

    [Fact]
    public async Task MalformedOrUnknownLink_ReturnsNull()
    {
        var f = new Fixture();

        var malformed = await f.Handler.Handle(new FinalizeSubmissionCommand("abc", Guid.NewGuid(), null, null, []), CancellationToken.None);
        f.Store.Target = null;
        var unknown = await f.Run(Guid.NewGuid(), null, null);

        Assert.Null(malformed);
        Assert.Null(unknown);
        Assert.Empty(f.Store.Entries);
    }

    [Fact]
    public async Task OverOwnerStorageQuota_Throws_NothingCopied_NoEntry_D37()
    {
        var f = new Fixture(new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000, StorageQuota = 10 });
        f.Transfers.Bytes = 8;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        await Assert.ThrowsAsync<StorageQuotaExceededException>(() => f.Run(draft, null, null, a));

        Assert.Empty(f.Blobs.Copies);
        Assert.Empty(f.Store.Entries);
        Assert.Empty(f.Events.Published);
        Assert.Equal(f.Collection.OwnerAppUserId, f.Transfers.LastOwner); // the owner's meter, not a guest's
    }

    [Fact]
    public async Task ExactlyAtOwnerStorageQuota_Accepted_D37()
    {
        var f = new Fixture(new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000, StorageQuota = 10 });
        f.Transfers.Bytes = 7;
        var draft = Guid.NewGuid();
        var a = F("a.txt", 3);
        f.Blobs.Seed(draft, a, 3);

        var r = await f.Run(draft, null, null, a);

        Assert.NotNull(r);
        Assert.Single(f.Store.Entries);
    }

    private static FinalizeFile F(string name, long size) => new() { FileId = Guid.NewGuid(), Name = name, SizeBytes = size };

    private sealed class Fixture
    {
        public Fixture(LimitsRecord? limits = null)
        {
            Collection = new Collection { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "T", LinkId = Link, RequireFiles = true };
            Store = new StubStore { Target = new SubmissionTarget(Collection, "Ana") };
            Transfers = new StubTransferStore();
            Blobs = new StubBlobStore();
            Events = new RecordingPublisher();
            Logger = new RecordingLogger();
            Handler = new FinalizeSubmissionHandler(
                Store, new StubOwnerLimits(limits ?? new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000, StorageQuota = 1_000_000 }), Transfers, Blobs, Events,
                new WaTelemetryReporter(Logger, System.Text.Encoding.UTF8.GetBytes("unit-test-key")), new ManualTimeProvider(Now),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<FinalizeSubmissionHandler>.Instance);
        }

        public Collection Collection { get; }
        public StubStore Store { get; }
        public StubTransferStore Transfers { get; }
        public StubBlobStore Blobs { get; }
        public RecordingPublisher Events { get; }
        public RecordingLogger Logger { get; }
        public FinalizeSubmissionHandler Handler { get; }

        public Task<FinalizeSubmissionResult?> Run(Guid draftId, string? name, string? email, params FinalizeFile[] files) =>
            Handler.Handle(new FinalizeSubmissionCommand(Link, draftId, name, email, files), CancellationToken.None);
    }

    private sealed class StubStore : ISubmissionStore
    {
        public SubmissionTarget? Target { get; set; }
        public SubmissionTarget? LaterTarget { get; set; }
        private int _reads;
        public bool ThrowOnSave { get; set; }
        public bool SaveReturns { get; set; } = true;
        public int EntryCount { get; set; }
        public int? LastMaxEntries { get; private set; }
        public List<CollectionEntry> Entries { get; } = [];
        public List<BlobRef> BlobRefs { get; } = [];
        public List<FileItem> FileItems { get; } = [];

        public Task<SubmissionTarget?> FindTargetAsync(string linkId, CancellationToken ct) =>
            Task.FromResult(++_reads >= 2 && LaterTarget is not null ? LaterTarget : Target);

        public Task<int> CountEntriesAsync(Guid collectionId, CancellationToken ct) => Task.FromResult(EntryCount);

        public Task<bool> SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, int maxEntries, CancellationToken ct)
        {
            if (ThrowOnSave) throw new InvalidOperationException("save failed");
            LastMaxEntries = maxEntries;
            if (!SaveReturns) return Task.FromResult(false);
            Entries.Add(entry);
            BlobRefs.AddRange(blobRefs);
            FileItems.AddRange(fileItems);
            return Task.FromResult(true);
        }
    }

    private sealed class StubTransferStore : ITransferStore
    {
        public Task<long> GetWorkspaceActiveStorageBytesAsync(Guid workspaceId, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> GetWorkspaceActiveTransferCountAsync(Guid workspaceId, CancellationToken ct) => throw new NotSupportedException();
        public long Bytes { get; set; }
        public Guid? LastOwner { get; private set; }

        public Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct)
        {
            LastOwner = ownerId;
            return Task.FromResult(Bytes);
        }

        public Task<bool> TransferExistsByLinkIdAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveFinalizeAsync(Transfer transfer, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, IdempotencyKey idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> GetActiveTransferCountAsync(Guid ownerId, CancellationToken ct) => throw new NotSupportedException();
        public Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, CancellationToken ct) => throw new NotSupportedException();
        public Task<GetMyTransferResult?> GetByOwnerAsync(Guid ownerId, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<MarkDeleteResult?> MarkDeletedAsync(Guid id, Guid ownerId, DateTime deletedAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubOwnerLimits(LimitsRecord limits) : IOwnerPlanLimits
    {
        public Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct) => Task.FromResult(limits);
    }

    private sealed class StubBlobStore : IBlobStore
    {
        private readonly Dictionary<string, long> _sizes = [];

        public List<(string Source, string Destination)> Copies { get; } = [];
        public List<string> Deleted { get; } = [];
        public bool ThrowOnDelete { get; set; }

        public void Seed(Guid draftId, FinalizeFile file, long actualSize) => _sizes[BlobPaths.StagingFile(draftId, file.FileId)] = actualSize;

        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
        {
            if (!_sizes.TryGetValue(sourcePath, out var size)) throw new KeyNotFoundException(sourcePath);
            _sizes[destinationPath] = size;
            Copies.Add((sourcePath, destinationPath));
            return Task.CompletedTask;
        }

        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(_sizes.GetValueOrDefault(path, -1L));

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(_sizes.ContainsKey(path));

        public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
        {
            if (ThrowOnDelete) throw new IOException("delete failed");
            Deleted.Add(path);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
