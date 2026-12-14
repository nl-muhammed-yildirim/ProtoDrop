# US-026-01 — Send my files to a collection without an account

**Feature:** F-COL-002 — Submission | **Status:** done (2026-11-28)

---

**Story:** As a contributor with no account, I want to open the collection link and upload my files, so that sending files to a collection takes as little effort as sending them to one person.
**Actor:** contributor (guest), collector (receives).
**Goal:** the same chunked upload UX as the landing page (F-TRF-001), pointed at a collection.

## Preconditions

- An open (or PastDue-in-grace) collection; guest opens `/collect/{linkId}`.

## Happy path

1. Contributor page: the request (who asks, title, description, due date), drop zone, then the fields (US-068-04; "Files for {title}" only when closed).
2. Drop files (or choose, F-TRF-017-1) → staging list → upload (UploadEngine, TA-8.3) → `draft` → SAS → `finalize` → `CollectionEntry` (Status=Received).
3. Confirmation: "Your files are in." + "Your files were delivered to {CollectorName}." (without a name: "Your files were delivered."; owner decision 2026-12-14, see FR-026-5)

## Alternative flows

- **No account ever**: the whole flow is guest (FR-026-1).
- **Files off (metadata-only collection)**: just the fields, no upload (F-COL-001 field setup).

## Acceptance criteria

```gherkin
Given I am a guest with files staged
When I submit to an open collection
Then a CollectionEntry with Status=Received is created
And the collector's dashboard shows my files

Given I see the confirmation screen
When I read it
Then it says my files are in and were delivered to the collector
```

## Edge cases

- Abandoned draft → 24 h staging lifecycle (TA-3.5, EC-026-4).
- Limit = owner's plan `MAX_TRANSFER_SIZE` (FR-026-4, pre-check client-side, server at draft).
- What is staged when finalize is called is what is submitted; a file removed during the upload is not in the entry. If every file of the Send was removed, nothing is submitted.
- After a failed row or finalize, the next Send of the same or fewer files continues the same draft while it can still succeed (the row's own Retry re-uploads a failed row); not after a permanent refusal, nor once its upload links have expired with bytes still to send or the API failed. A new draft re-uploads every row.
- After a finalize with an unknown outcome, the same files and fields replay (one entry). Changed files, name or email use a new draft: if the first finalize was stored, the collector gets two entries, the later one correct.
- Leaving the page before finalize cancels the Send; a finalize already on the wire is not recalled.

## UI notes

- Contributor page = landing-page upload UX (drop zone 4.1, file rows 4.2, progress) + the name and email fields below it (US-068-04).
- Confirmation screen: single card, "Your files are in." + next step + **Send something else** (same collection) / **Done** (→ `/`).

## Technical notes

- Endpoints 28/29 (TA-4.2 extension): draft + finalize, per-file `cwr` SAS (TA-3.6, 2 h).
- `collection.entry.created` (TA-5.3 extension) → collector notification (F-COL-005 pipeline).
- Blob layout `collections/{cid}/entries/{eid}/files/{fileId}` (TA-3.5 addition).

## Links

- Feature: `COL-002-submission.md` (FR-026-1, FR-026-2, FR-026-5, AC-026-1)
- Architecture: TA-8.3, TA-3.6, TA-3.5
- Related: F-TRF-001 (upload engine), F-COL-003 (dashboard)
