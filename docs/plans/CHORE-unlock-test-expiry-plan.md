# CHORE-unlock-test-expiry — recipient body expectations include expiresAt (issue #910)

## 1. Goal

Bring the exact-string recipient bodies in `UnlockEndpointTests` up to date with the `expiresAt` key that T-063-01-01 added. Exit check: the class passes 29/29 (22/29 on 11a671d) with no change under `src/`.

## 2. Design & Decisions

- **The product is right, the tests are stale.** Endpoint 4 (TA-4.2 #4, D-32, FR-063-1) emits `expiresAt` last, as ISO UTC, in the full view (`src/wa.api/Endpoints/PublicTransferEndpoints.cs:41`). The gate view carries `null` (FR-003-6, TA-9.6; `docs/plans/T-063-01-01-plan.md:15`).
- **D1: a fixed expiry, 2099-12-20 09:30:00 UTC.** Second precision survives datetime2 exactly and serializes without a fraction. The year makes the text unmistakable in the leak check and is never in the past. `PublicTransferLookup` reads Status only, so the date does not affect the terminal-status tests either.
- **D2: the expected wire text is its own literal**, not formatted from the DateTime, so the test pins the wire format.
- **D3: `SeedTransferAsync` gets an optional last parameter `DateTime? expiresAtUtc = null`**, the same shape as `tests/wa.api.integration/PublicTransferEndpointTests.cs:381`. Its direct callers keep now + 7 days. `SeedGateAsync` always passes the constant; its signature and its callers do not change.
- **Other users of `SeedGateAsync` still hold:** `TerminalTransfer_GatedAndUngated_SameStatusAndBody`, `PublicRoutes_AnswerByStatus_NotFoundBodyEqualsUnknownLink` and `PublicRoutes_DraftWithoutPassword_AnswerNotFound` compare statuses, or bodies with each other, and never read the expiry.
- **No other stale body:** a search of `tests/` finds no other exact-string recipient body. The key list at `tests/wa.api.integration/PublicTransferEndpointTests.cs:83` already ends with `expiresAt`.

## 3. Implementation Plan

All edits are in `tests/wa.api.integration/UnlockEndpointTests.cs`. Use the exact text under FILES FOR CODER.

1. Add the two expiry fields after `GateNote`; correct the tails of `GateBody` and `FullBody`; pass the expiry in `SeedGateAsync` (edits A-D).
2. Add the date to `fullViewValues` in `GatedTransfer_NotUnlocked_ReturnsGateViewBody` (edit E).
3. Add the optional parameter to `SeedTransferAsync` (edits F-G).
4. Verify from the worktree root; Docker must be running:
   - `dotnet test tests/wa.api.integration --filter "FullyQualifiedName~UnlockEndpointTests"`: 29 passed, 0 failed (about 5 minutes; use a 10-minute timeout)
   - `dotnet test tests/wa.domain.unit`, `dotnet test tests/wa.application.unit`, `dotnet test tests/wa.workers.unit`: green
   - `dotnet format src/wa.slnx --verify-no-changes`: exit 0
   - `git status -s`: only `tests/wa.api.integration/UnlockEndpointTests.cs`

   The orchestrator runs the full integration suite, not the Coder.
5. Commit only that file: `fix: CHORE-unlock-test-expiry — recipient body expectations include expiresAt`.

| AC | Proven by |
|---|---|
| AC-1 | `GatedTransfer_NotUnlocked_ReturnsGateViewBody` (4 cases): exact `GateBody`, and the stored date is absent |
| AC-2 | `UngatedTransfer_ReturnsFullViewBody` (2 cases), `GatedTransfer_ValidToken_ReturnsFullViewBody`: exact `FullBody` |
| AC-3 | The filtered class run, and the `git status` check |

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `tests/wa.api.integration/UnlockEndpointTests.cs` | MODIFY | Edits A-G below; nothing else |

**A.** After `private const string GateNote = "gate-note-7f3a";` (line 321) and a blank line, insert:

```csharp
    private static readonly DateTime GateExpiry = new(2099, 12, 20, 9, 30, 0, DateTimeKind.Utc); // second precision — exact datetime2 round trip

    private const string GateExpiryJson = "2099-12-20T09:30:00Z"; // GateExpiry on the wire (TA-4.2#4: ISO UTC)
```

**B.** Last line of `GateBody` (line 325) becomes:

```csharp
        + "\"orgName\":null,\"orgLogoUrl\":null,\"scheduledSendAt\":null,\"adsEnabled\":false,\"expiresAt\":null}";
```

**C.** Last line of `FullBody` (line 332; the same old text as B, so edit each with its surrounding lines) becomes:

```csharp
        + "\"orgName\":null,\"orgLogoUrl\":null,\"scheduledSendAt\":null,\"adsEnabled\":false,\"expiresAt\":\"" + GateExpiryJson + "\"}";
```

**D.** The first statement of `SeedGateAsync` (line 336) becomes:

```csharp
        var transferId = await SeedTransferAsync(status, linkId, maxDownloads: 5, downloadsCount: 2, password: password, note: GateNote, expiresAtUtc: GateExpiry);
```

**E.** `fullViewValues` (lines 365-369) becomes:

```csharp
        string[] fullViewValues =
        [
            "first-gate.txt", "second-gate.txt", "734003", "421117", "1155120", GateNote, "2099-12-20", // the date part of GateExpiry
            first.ToString("n"), second.ToString("n"), first.ToString("D"), second.ToString("D")
        ];
```

**F.** `SeedTransferAsync` signature (line 510): append the parameter after `string? note = null`:

```csharp
    private async Task<Guid> SeedTransferAsync(int status, string linkId, string? senderEmail = null, int maxDownloads = 1, int downloadsCount = 0, long totalBytes = 0, string? password = null, string? note = null, DateTime? expiresAtUtc = null)
```

**G.** In the same method, the initializer line 525 becomes:

```csharp
            ExpiresAtUtc = expiresAtUtc ?? DateTime.UtcNow.AddDays(7),
```

Line numbers are those of 11a671d, before any edit. Keep LF line endings. No new usings.

## 4. Open Questions / Risks

- None open. The root gap (the integration job runs only on PRs into `main`) is a CI policy choice and out of scope here.
