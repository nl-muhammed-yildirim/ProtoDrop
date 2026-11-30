# CHORE-zero-byte-upload plan — a 0-byte file is really uploaded

## 1. Goal

A 0-byte file is stored at its minted staging URL before its row turns done, so transfer and collection finalize succeed (EC-001-3). **Exit check:** the 8 web tests below fail on 1cc5ef1 and pass after the change; wa.web gate green; the 2 server guard tests green.

Root cause: `src/wa.web/src/core/upload/UploadEngine.ts:124` marks an empty file done without any request, so the server's copy of the staging blob throws BlobNotFound and finalize answers 500. Landing and collection (`src/wa.web/src/features/collections/submission.ts:109`) share this engine: one fix.

## 2. Design & Decisions

- **D1 One empty Put Blob** (TA-8.3; SAS cwr, TA-3.6): BlockBlobClient upload with an empty body and length 0. FR-001-7 bans a single PUT only above 10 MiB. An empty block list is not used: Azurite accepts it, but real Azure was not tested and Microsoft's pages do not state it. The old comment's claim is removed and not replaced by another claim about Azure. The create/write SAS allows the overwrite, so a repeated PUT is idempotent.
- **D2 Reuse the attempt loop.** `blockOffsets(0)` becomes `[0]`: an empty file is one empty part. The worker picks upload or stageBlock for that part; the commit is skipped for size 0. MAX_ATTEMPTS, backoff via sleepFn, recordAttempts, the 503 flag, upload_failed (existing event and props), failed row and Retry are the same lines as for blocks. No new helper, no second loop. Only one worker gets the part, so exactly one request per attempt.
- **D3 Missing File or URL -> failed, no request.** The early return is gone, so the existing guard applies. `start()` stores an absent minted URL as an empty string, which `url == null` lets through to the client constructor (it throws outside the try and breaks "start never rejects"). The guard becomes `!url`; this also fixes the same latent defect for non-empty files. No telemetry from this guard (T-012-02, unchanged).
- **D4 Progress:** `progressFor` keeps returning 1 for size 0; it is reached only after the PUT succeeded. A failed empty row stays at 0. `totals` yields 0 bytes, no division. Retry re-sends (nothing was marked complete); `requeueAll` clears the completed set, so the file is uploaded to the new draft's URL.
- **D5 Body:** the empty string. The web SDK is 12.24.0; under the stubbed fetch it issues a PUT with a 0-byte body. Content-Length is set by the browser (a forbidden header, not settable by script). The bicep CORS rule already allows PUT and all headers. No SDK, SAS, CORS or environment change.
- **D6 No production .NET change.** Read from code:
  - Draft: transfer (`src/wa.application/UseCases/Transfers/CreateDraftHandler.cs:37`) and collection (SubmissionSize) compare upper limits only; JSON parsing has no minimum.
  - Finalize: `src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:110` and `src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs:94` copy, then require declared == actual; 0 == 0 passes. "Files required" tests the file count, not the bytes. No size check constraint in the database; telemetry does not divide.
  - Copy/size: `src/wa.infrastructure/Blob/AzureBlobStore.cs:110` SyncCopyFromUri has no size condition; properties give length 0.
  - Zip: sum <= cap passes, an empty stream copies to an empty entry. Download URL: mints a SAS, size is not read.
- **D7 Untouched:** limits, schema, telemetry names, i18n, styles, the 500 mapping of a missing blob.

## 3. Implementation Plan

1. Tests first (EC-001-3): apply diffs 2 and 3. Run `npx vitest run src/core/upload/UploadEngine.test.ts src/features/collections/submission.test.ts` in src/wa.web: exactly **8 fail** — all 7 in "UploadEngine 0-byte file (EC-001-3)" and 1 in submission.test ("a 0-byte file is stored by an empty PUT before the finalize call").
2. Apply diff 1. Same command: all pass.
3. Server guards, snippets 4 and 5. They **pass with and without the fix** (the server half was already right; they keep it so). Run dotnet test tests/wa.api.integration with the filter "FullyQualifiedName~FinalizeEndpointTests|FullyQualifiedName~CollectionSubmissionEndpointTests" (Docker required).
4. Gate: domain, application and workers unit tests; in src/wa.web `npm run lint && npm run test:run && npm run build`; theme, contrast and telemetry-pii scripts.
5. Manual (orchestrator): repeat the reproduction in Chromium on landing and /collect/{link}, empty file alone and with a 5-byte file: one PUT without comp= answering 201, then finalize 201; download the empty file and the zip.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/core/upload/UploadEngine.ts` | MODIFY | Diff 1 |
| `src/wa.web/src/core/upload/UploadEngine.test.ts` | MODIFY | Diff 2: record x-ms-blob-type; 7 tests |
| `src/wa.web/src/features/collections/submission.test.ts` | MODIFY | Diff 3: 1 test with the real start |
| `tests/wa.api.integration/FinalizeEndpointTests.cs` | MODIFY | Snippet 4: 1 fact, before the Helpers section |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | MODIFY | Snippet 5: 1 fact, after GuestSubmitsTwoFiles |

Diffs 1-3 were run by the Architect in a scratch copy (8 red before, all green after). Snippets 4-5 were not run.

**Diff 1**

```diff
--- a/src/wa.web/src/core/upload/UploadEngine.ts
+++ b/src/wa.web/src/core/upload/UploadEngine.ts
@@ -95,7 +95,9 @@
   useUploadEngine.setState({ files, overall: totals(files) })
 }
 
+/** Offsets to send; an empty file is one empty part at offset 0, so it runs through the same attempt loop (EC-001-3). */
 function blockOffsets(size: number): number[] {
+  if (size === 0) return [0]
   const offsets: number[] = []
   for (let off = 0; off < size; off += BLOCK_SIZE_BYTES) offsets.push(off)
   return offsets
@@ -121,12 +123,10 @@
   size: number,
   url: string | undefined,
 ): Promise<boolean> {
-  if (size === 0) { setStatus(id, 'done'); setProgress(id, 1); return true } // Azure rejects an empty blocklist — no client call needed
-
   const done = completedOffsets.get(id) ?? new Set<number>()
   completedOffsets.set(id, done)
   const offsets = blockOffsets(size).filter((off) => !done.has(off))
-  if (file == null || url == null) { setStatus(id, 'failed'); return false } // nothing to send with
+  if (file == null || !url) { setStatus(id, 'failed'); return false } // nothing to send with
 
   const client = new BlockBlobClient(url, undefined, { retryOptions: { maxTries: 1 } })
   let nextIndex = 0 // shared cursor — atomic between awaits in single-threaded JS (TA-8.3 pool)
@@ -140,7 +140,8 @@
       let staged = false
       for (let attempt = 0; attempt < MAX_ATTEMPTS && !staged; attempt += 1) {
         try {
-          await client.stageBlock(blockId(size, off), file.slice(off, off + len), len)
+          if (size === 0) await client.upload('', 0) // EC-001-3: one empty Put Blob; finalize copies this blob
+          else await client.stageBlock(blockId(size, off), file.slice(off, off + len), len)
           done.add(off)
           setProgress(id, progressFor(id, size)) // bytes uploaded so far (TA-8.3 — bytes-based)
           staged = true
@@ -175,7 +176,8 @@
   }
 
   try {
-    await client.commitBlockList(blockOffsets(size).map((off) => blockId(size, off)))
+    // An empty file is complete after its single PUT: there are no blocks to commit.
+    if (size > 0) await client.commitBlockList(blockOffsets(size).map((off) => blockId(size, off)))
   } catch {
     setStatus(id, 'failed') // staged blocks stay resumable; progress frozen (FR-001-5)
     setBlobUnavailable(id, false) // T-013-04: a commit failure is not a blob-503 degradation — the row keeps the generic copy.
```

**Diff 2**

```diff
--- a/src/wa.web/src/core/upload/UploadEngine.test.ts
+++ b/src/wa.web/src/core/upload/UploadEngine.test.ts
@@ -10,7 +10,7 @@
 const state = () => useUploadEngine.getState()
 
 // ── T-001-06 harness: capture every request the real BlockBlobClient makes against a stubbed fetch. ───────────────
-interface CaptureEntry { method: string; url: string; bodyBytes: number | null }
+interface CaptureEntry { method: string; url: string; bodyBytes: number | null; blobType: string | null }
 
 let entries: CaptureEntry[] = []
 function stageUrl(url: string): boolean { return url.includes('comp=block') && !url.includes('comp=blocklist') }
@@ -34,7 +34,7 @@
         const buf = await req.arrayBuffer()
         bodyBytes = buf.byteLength
       }
-      entries.push({ method: req.method, url: req.url, bodyBytes })
+      entries.push({ method: req.method, url: req.url, bodyBytes, blobType: req.headers.get('x-ms-blob-type') })
       return responder ? responder(req) : new Response(null, { status: 201 })
     },
   )
@@ -362,6 +362,117 @@
   })
 })
 
+// ── 0-byte files (EC-001-3): one empty Put Blob through the same attempt loop. ────────────────────────────────────
+describe('UploadEngine 0-byte file (EC-001-3)', () => {
+  const emptyUrl = 'https://host/c/empty?sv=2024&sp=cwr'
+  const stageEmpty = () => state().addFiles([{ name: 'empty.bin', size: 0, file: new File([], 'empty.bin') }])
+  const toEmpty = () => entries.filter((e) => e.url.includes('/empty?'))
+
+  it('sends exactly one empty BlockBlob PUT to the minted URL, then the row is done', async () => {
+    stubFetch()
+    stageEmpty()
+
+    await state().start(makeDraft([emptyUrl]))
+
+    expect(entries).toHaveLength(1)
+    expect(entries[0].method).toBe('PUT')
+    expect(entries[0].url).toBe(emptyUrl) // no comp= parameter: neither a block nor a block list
+    expect(entries[0].blobType).toBe('BlockBlob')
+    expect(entries[0].bodyBytes ?? 0).toBe(0)
+    expect(state().files[0]).toMatchObject({ status: 'done', progress: 1 })
+    expect(state().overall).toEqual({ sentBytes: 0, totalBytes: 0 })
+  })
+
+  it('uploads next to a non-empty file: one PUT for the empty file, the block path for the other', async () => {
+    stubFetch()
+    stageEmpty()
+    state().addFiles([{ name: 'five.bin', size: 5, file: new File(['12345'], 'five.bin') }])
+
+    await state().start(makeDraft([emptyUrl, 'https://host/c/five?sv=2024&sp=cwr']))
+
+    expect(toEmpty()).toHaveLength(1)
+    const five = entries.filter((e) => e.url.includes('/five?'))
+    expect(five.filter((e) => stageUrl(e.url))).toHaveLength(1)
+    expect(five.filter((e) => commitUrl(e.url))).toHaveLength(1)
+    expect(five).toHaveLength(2)
+    expect(state().files.map((f) => f.status)).toEqual(['done', 'done'])
+    expect(state().overall).toEqual({ sentBytes: 5, totalBytes: 5 })
+  })
+
+  it('retries with the block backoff, then fails the row and emits upload_failed once; Retry uploads it', async () => {
+    const waits: number[] = []
+    setSleepFnForTests(async (ms) => { waits.push(ms) })
+    clientTelemetryLog.splice(0)
+    let down = true
+    stubFetch(() => new Response(null, { status: down ? 404 : 201 }))
+    const [id] = stageEmpty()
+
+    await state().start(makeDraft([emptyUrl]))
+
+    expect(entries).toHaveLength(MAX_ATTEMPTS)
+    expect(waits).toEqual([...RETRY_BACKOFF_MS])
+    expect(state().files[0]).toMatchObject({ status: 'failed', progress: 0, isBlobUnavailable: false })
+    expect(fileAttempts.get(id)?.retries).toBe(MAX_ATTEMPTS - 1)
+    expect(clientTelemetryLog.filter((e) => e.event === 'upload_failed').map((e) => e.props)).toEqual([{ fileId: id, retries: MAX_ATTEMPTS - 1 }])
+
+    down = false
+    await state().retry(id)
+
+    expect(entries).toHaveLength(MAX_ATTEMPTS + 1)
+    expect(entries[MAX_ATTEMPTS].url).toBe(emptyUrl)
+    expect(state().files[0]).toMatchObject({ status: 'done', progress: 1 })
+    expect(fileAttempts.get(id)?.retries).toBe(0)
+  })
+
+  it('a blob 503 on the empty PUT sets the degraded flag and the blob_unavailable reason', async () => {
+    clientTelemetryLog.splice(0)
+    stubFetch(() => new Response('blob down', { status: 503 }))
+    const [id] = stageEmpty()
+
+    await state().start(makeDraft([emptyUrl]))
+
+    expect(entries).toHaveLength(MAX_ATTEMPTS)
+    expect(state().files[0]).toMatchObject({ status: 'failed', isBlobUnavailable: true })
+    expect(clientTelemetryLog.filter((e) => e.event === 'upload_failed').map((e) => e.props)).toEqual([{ fileId: id, retries: MAX_ATTEMPTS - 1, reason: 'blob_unavailable' }])
+  })
+
+  it('a transient failure is retried within the same run', async () => {
+    let calls = 0
+    stubFetch(() => new Response(null, { status: (calls += 1) === 1 ? 408 : 201 }))
+    const [id] = stageEmpty()
+
+    await state().start(makeDraft([emptyUrl]))
+
+    expect(entries).toHaveLength(2)
+    expect(state().files[0].status).toBe('done')
+    expect(fileAttempts.get(id)?.retries).toBe(1)
+  })
+
+  it('requeueAll + a new draft uploads the empty file again, to the new URL', async () => {
+    stubFetch()
+    stageEmpty()
+    await state().start(makeDraft([emptyUrl]))
+
+    state().requeueAll()
+    await state().start(makeDraft(['https://host/c/empty2?sv=2024&sp=cwr']))
+
+    expect(entries.map((e) => new URL(e.url).pathname)).toEqual(['/c/empty', '/c/empty2'])
+    expect(state().files[0].status).toBe('done')
+  })
+
+  it('without a File or a minted URL the row fails with no request', async () => {
+    stubFetch()
+    state().addFiles([{ name: 'nofile.bin', size: 0 }])
+    stageEmpty()
+    state().addFiles([{ name: 'five.bin', size: 5, file: new File(['12345'], 'five.bin') }])
+
+    await state().start(makeDraft(['https://host/c/nofile?sv=2024&sp=cwr'])) // rows 2 and 3 got no URL
+
+    expect(entries).toHaveLength(0)
+    expect(state().files.map((f) => f.status)).toEqual(['failed', 'failed', 'failed'])
+  })
+})
+
 describe('requeueAll (US-026-01)', () => {
   it('puts every row back to queued with zero progress and no failure flag', () => {
     state().addFiles([{ name: 'a.bin', size: 10 }, { name: 'b.bin', size: 20 }])
```

**Diff 3** (realStart is read at module load because the other tests replace start in the shared store)

```diff
--- a/src/wa.web/src/features/collections/submission.test.ts
+++ b/src/wa.web/src/features/collections/submission.test.ts
@@ -4,6 +4,8 @@
 import { useUploadEngine } from '../../core/upload/UploadEngine'
 import type { Draft } from '../../core/upload/UploadEngine'
 import { buildSubmissionPayload, resetPendingSubmission, submissionKey, submitToCollection } from './submission'
+
+const realStart = useUploadEngine.getState().start // captured before any test replaces it
 
 const LINK = 'abcd2345'
 const DRAFT = 'd'.repeat(32)
@@ -86,6 +88,23 @@
     })
   })
 
+  it('a 0-byte file is stored by an empty PUT before the finalize call (EC-001-3)', async () => {
+    useUploadEngine.setState({ start: realStart })
+    useUploadEngine.getState().addFiles([{ name: 'empty.txt', size: 0, file: new File([], 'empty.txt') }])
+    const fetchFn = stubFetch(json(201, draftBody(1)), new Response(null, { status: 201 }))
+    fetchFn.mockResolvedValueOnce(json(201, { collectorName: 'Ana' }))
+
+    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'submitted', collectorName: 'Ana' })
+
+    const urls = fetchFn.mock.calls.map((call) => String(call[0]))
+    expect(urls).toEqual([
+      `${API_BASE}/public/collections/${LINK}/submissions/draft`,
+      draftBody(1).files[0].uploadUrl,
+      `${API_BASE}/public/collections/${LINK}/submissions/draft/${DRAFT}/finalize`,
+    ])
+    expect((fetchFn.mock.calls[1][1] as RequestInit).method).toBe('PUT')
+  })
+
   it('after uploadIncomplete, a re-send finalizes the SAME draft once the retried rows are done (no second draft)', async () => {
     useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
     const start = fakeStart('failed')
```

**Snippet 4** (helpers exist in the class; the draft helper stages 1024 bytes, which UploadStagingAsync overwrites)

```csharp
    [Fact]
    public async Task Finalize_Endpoint_ZeroByteFile_IsCopiedAndFinalized() // EC-001-3
    {
        var (draftId, fileId) = await SetupDraftAndStagedBlobAsync("empty.txt", "text/plain");
        await UploadStagingAsync(draftId, fileId, []);

        using var response = await PostFinalizeAsync(draftId, BuildPayload(fileId, "empty.txt", 0L, "text/plain"), "key-empty");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(0, doc.RootElement.GetProperty("totalBytes").GetInt64());
        var transferId = new Guid(doc.RootElement.GetProperty("id").GetString()!);
        var store = new AzureBlobStore(_svc);
        Assert.Equal(0, await store.GetSizeAsync(BlobPaths.TransferFile(transferId, fileId)));
    }
```

**Snippet 5** (SubmitAsync drafts with the real 0 size, stages and finalizes)

```csharp
    [Fact]
    public async Task GuestSubmitsZeroByteFile_EntryReceived_BlobCopied() // EC-001-3
    {
        await StartAsync();

        using var response = await SubmitAsync("Bo", null, Array.Empty<byte>());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("received", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("fileCount").GetInt32());
        Assert.Equal(0, body.GetProperty("sizeBytes").GetInt64());
        var blobRef = await _db.Set<BlobRef>().AsNoTracking().SingleAsync();
        var cut = blobRef.BlobPath.IndexOf('/');
        var blob = _svc.GetBlobContainerClient(blobRef.BlobPath[..cut]).GetBlobClient(blobRef.BlobPath[(cut + 1)..]);
        Assert.Equal(0, (await blob.GetPropertiesAsync()).Value.ContentLength);
    }
```

Callers: uploadFile is called only by start and retry in the same file; blockOffsets only by uploadFile and progressFor (which returns before it for size 0). Signatures do not change; StagingRows needs no change. No existing test relies on the early return. Do not edit other facts in the two C# classes.

## 5. Open Questions / Risks

- Real Azure Storage was not exercised; Put Blob with length 0 was verified on Azurite. Check once on the next Azure deployment.
- Seen, out of scope: on the landing page a second Send after a failed row or failed finalize mints a new draft while done rows are not requeued (StagingList send, unlike submission.ts, which calls requeueAll). Affects files of any size; needs its own task.
- Open decisions: none. No package, schema, limit, environment or telemetry change.
