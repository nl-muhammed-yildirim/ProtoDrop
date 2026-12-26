# T-033-01 review round 1 — FAIL (2 findings)

- Issue: #486 T-033-01 "Get the signed document" (story US-033-01, feature F-SGN-004)
- PR: #980 (base develop, head feature/T-033-01 at bee97f44)
- Plan: docs/plans/T-033-01-plan.md (commit 108b822a)
- Reviewed: origin/develop...HEAD

## Verdict
FAIL. Wiring is correct. File boundary matches FILES FOR CODER. verify_plan --done clean. CI green on bee97f44. Two findings block a PASS: one blocker (test gap on AC-033-1), one major (event flood and duplicate `document.completed`).

## Findings

### 1 — blocker — AC-033-1 not proven (test gap)
- Files: `tests/wa.workers.unit/Documents/DocumentFinalFunctionTests.cs:94` (`HappyPath_UploadsFinal_PublishesCompleted_LogsTelemetry`), `tests/wa.workers.unit/Documents/PdfSharpFinalPdfComposerTests.cs:30`.
- Problem: every test uses one signer. Nothing asserts the date stamp text or that each signature is drawn. Deleting the `DrawString` call in `src/wa.workers/PdfSharpFinalPdfComposer.cs` (or `src/wa.infrastructure/Documents/PdfSharpFinalPdfComposer.cs`, wherever the composer lives) would still pass. The real `DocumentStore` returning `Completed=true` on the last sign is covered only through a stub.
- Done when:
  - a composer test with 2 signers on the same page asserts 2 image XObjects on that page;
  - the same test asserts the content stream contains `FormatStamp` output for each signer (e.g. `2026-12-25 10:00 UTC`);
  - optional: an integration assertion that the last sign leaves the document Completed and that `DocumentStore.TrySignAsync` returns `Completed: true`.

### 2 — major — duplicate and flooding events, delete of a concurrent blob
- Files: `src/wa.workers/DocumentFinalFunction.cs` (final_failed branch, `document.completed` publish, generic catch); `GetDocumentFinalUrlHandler.cs:63` re-fires the trigger on every 202.
- Problem 1 (flood): the tracking page polls every 2 s for up to 180 s and each 202 re-fires the trigger. With a missing signature (EC-033-1) each run publishes another `document.final_failed`, up to about 90 per page view.
- Problem 2 (duplicates): concurrent runs during a cold start all pass the `ExistsAsync(finalPath)` check, each uploads (overwrite) and each publishes `document.completed`. Spec F-SGN-004 line 68 says "all parties emailed exactly once"; US-033-02 emails on this event.
- Problem 3 (delete): the generic catch deletes `finalPath`, so a failing concurrent run can delete a good `final.pdf` another run just wrote.
- Done when:
  - `document.completed` is published at most once per document (for example, upload with an if-none-match condition and publish only when this run created the blob);
  - repeat `document.final_failed` is deduplicated or limited;
  - the catch does not delete a blob this run did not write;
  - a test proves a second run does not publish a second `document.completed`.

## AC coverage

| ID | Test | Result |
|---|---|---|
| AC-033-1 | `SignDocumentHandlerTests.LastSigner_Completed_FiresFinalTrigger`; `DocumentFinalFunctionTests.HappyPath_UploadsFinal_PublishesCompleted_LogsTelemetry`; `DocumentFinalEndpointTests.Completed_NoBlob_202_PollAfter2`; web "completed shows … Preparing" | FAIL (partial, finding 1) |
| AC-033-3 | `GetDocumentFinalUrlHandlerTests.FileExists_ReturnsMintedUrl_NoTrigger`; `DocumentFinalEndpointTests.Completed_WithFinalBlob_200_ReadOnlySasSignedPdf`; web "202 then 200 shows Download final" | PASS |
| EC-033-1 | `DocumentFinalFunctionTests.MissingSignature_500_PublishesFinalFailed_NoFinal` | PASS (flood part of finding 2) |
| EC-033-2 | `FinalDocumentLayoutTests.*`; `PdfSharpFinalPdfComposerTests.PageNumberTwo_AddsXObjectToPageTwoOnly` | PASS |
| EC-033-3 (client only) | web "410 shows a disabled Expired button and the note" | PASS (server side deferred to T-033-01-02) |
| EC-033-4 | `GetDocumentFinalUrlHandlerTests.Voided_ReturnsNull_NoTrigger`; `DocumentFinalFunctionTests.Voided_404_NoFinal`; `DocumentFinalEndpointTests.Voided_404` | PASS |

## Gates
- Local: `python scripts/gate.py --integration DocumentFinalEndpointTests SignDocumentEndpointTests VoidDocumentEndpointTests` PASS (domain 468, application 1457, workers 153, web 2414, api.integration filtered 36/36, lint, build, bundle, theme, contrast, PII, format).
- CI on PR 980 (head bee97f44): all green; integration skipped on develop PRs.
- Design fidelity: N/A (no tracking or document mockup in `docs/design/web-redesign/`).

## Plan deviations
None.
