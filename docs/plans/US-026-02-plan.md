# US-026-02 plan — Fill in only what's required (F-COL-002, T-043 slice 2)

## 1. Goal

The finalize (#29) enforces the collection's field setup: a required name or email that is missing or blank becomes 400 VALIDATION on `senderName` / `senderEmail`, and any email that is given must be a valid address (EC-026-5). A name that is not required and not given is stored as NULL and shown as "Anonymous". An entry with no email publishes collection.entry.created with `senderEmail: null`, so the T-046 contributor email has nothing to send (EC-026-1). `/collect/{linkId}` checks the same rules before the draft is created and shows the errors inline, so no bytes upload on a form that will fail.
**Exit check:** new `FinalizeSubmissionHandlerTests` facts, new `CollectionSubmissionEndpointTests` facts (dotnet test on the integration project filtered to FullyQualifiedName~CollectionSubmissionEndpointTests, Docker running), new vitest cases in `fieldSetup.test.ts` / `submission.test.ts` / `CollectPage.test.tsx` all green, plus the AGENT.md §4 per-task gate.

## 2. Design & Decisions

No DECISION is needed. This story adds no limit, closed-set member, ProblemCode, telemetry name, event field, column or PII field:

| Item | Decision | Source / why |
|---|---|---|
| "Anonymous" fallback | **Store NULL, render "Anonymous"** at display time. Finalize keeps `SenderName = null` (as today, `FinalizeSubmissionHandler.cs:59`). The "Anonymous" text belongs to the dashboard (US-027-01, i18n) and is not built here. | FR-026-6 makes `SenderName?` nullable. FR-027-1 / US-027-01 say "sender name (or "Anonymous")" and "Anonymous entries render 'Anonymous'", which is a render rule. A stored literal would be English-only and could not be told apart from a contributor actually named "Anonymous". |
| Where server validation lives | Inside `FinalizeSubmissionHandler`, through new `CollectionValidationException` factories. The endpoint already maps these to 400 VALIDATION with a field error (`CollectionEndpoints.cs:128-130`), so no endpoint change is needed. | US-026-02 technical notes ("validation in `FinalizeSubmissionCommand`"). Collections precedent: handler-thrown `CollectionValidationException`, not FluentValidation (TA-4.1.3 Problem shape). |
| Check order | files required (existing) → name required → name length (existing) → email required → email length (existing) → email format. Everything runs **before** any blob copy, so a 400 leaves the staged blobs and the draft usable. | `FinalizeSubmissionHandler.cs:57-64` |
| Email rule (server) | Reuse the repo's rule: .NET `MailAddress` (no package, no regex, `SignupHandler.cs:110-122`, `SendTransferHandler.cs:232-244`). Add one guard: `new MailAddress(e).Address == e`, which rejects the display-name form `bo <bo@x.com>` that `MailAddress` would otherwise accept. Copied as a private helper, which is the repo pattern (every handler keeps its own `IsValidEmail`). Extracting a shared helper would be a drive-by refactor. | TA-4.2a "no regexes" comment in SignupHandler |
| Optional email given but invalid | **Rejected (400 `senderEmail`)**, the same as a required one. Only an empty optional email skips validation. | Issue: "no validation if empty". EC-026-5 "optional → normalized-or-empty": the value is either normalized or empty, never a stored broken address that F-COL-005 would later try to email. See Open Questions. |
| Normalization | trim, lowercase (server, already at `:62`). Client `buildSubmissionPayload` lowercases too (US-026-02 edge case). | US-026-02 edge cases |
| No email → no confirmation email | Payload stays exactly `{ collectionId, entryId, senderEmail, sizeBytes, fileCount }` (TA-5.3 row, `docs/03-technical-architecture.md:655`). `senderEmail` is **null** when no email was given. **Contract for T-046:** the contributor confirmation is sent only when `senderEmail` is a non-null string. Today f-email routes nothing for this type (`src/wa.workers/EmailEnvelopeDispatcher.cs:57-63` `_ => null`; tripwire `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs:58`). | EC-026-1, FR-026-5 |
| Client rule | New pure `validateContributor(setup, values)` in `fieldSetup.ts`, next to `contributorFields` (rendering and validation both pure functions of the setup, unit-tested). Email format reuses `validateAddress` (`src/wa.web/src/features/sender/recipients.ts:27`, the "pre-flight; server MailAddress is the real rule" check). Cross-feature import precedent: `landing/StagingList.tsx:13-14`. | US-026-02 technical notes |
| Inline validation UX | Form gets `noValidate`, so the browser's native bubbles never replace our messages. Inputs keep `required` / `aria-required` (US-025-03 facts read `.required`). Errors show on submit, and the email error also shows on blur when the field is non-empty. Typing clears that field's error. Each error is a `<p id="cp-{key}-error" class="cp-field-error" role="alert">` linked with `aria-describedby`; the input gets `aria-invalid="true"`. The first invalid field gets focus. Submit is blocked before the draft. | EC-026-5, UI-Reference §5 form pattern |
| Server 400 on a sender field (client) | `submitToCollection` maps 400 with `errors[0].field` ∈ {`senderName`, `senderEmail`} to a new outcome `invalidField`, and **keeps** the pending draft (no blob was copied, so a corrected re-send finalizes the same draft without re-uploading). Any other 400 still clears it (`submission.ts:114-116`). The page shows the server `details` under that field (AC-026-3 `tooLarge` precedent for server text). | `submission.ts:60-67`, `:112-117` |
| Copy / layout | The fields card above the drop zone with one field per row is already built (`CollectPage.tsx:118-147`). "Your name" / "Your email" + the `--fs-small` mark "Required"/"Optional" (`.cp-field-mode`, `index.css:1330-1334`) already give "Your email (optional)". No relabel: the US-025-03 facts assert these marks. New keys: collect.guest.nameRequired "Enter your name.", collect.guest.emailRequired "Enter your email.", collect.guest.emailInvalid "Enter a valid email address." in all 8 locales (parity test `src/wa.web/src/core/i18n/init.test.ts:51-57`). No exclamation marks. | US-026-02 UI notes |

Onion: domain untouched; application (handler + exception); api untouched; web feature files only (TA-8.x). TA-4.2 row 29 and the TA-5.3 null-email note are updated at docs close-out, not by the Coder.

## 3. Implementation Plan

1. **Application: validation factories.** `src/wa.application/UseCases/Collections/CollectionValidationException.cs`: add `ForSenderNameRequired()` → ("senderName", "Enter your name."), `ForSenderEmailRequired()` → ("senderEmail", "Enter your email."), `ForSenderEmailInvalid()` → ("senderEmail", "Enter a valid email address."), each with XML docs (golden rule 10).
2. **Application: handler.** `FinalizeSubmissionHandler.cs`: after the files check (`:57`), add `if (senderName is null && collection.RequireName) throw ForSenderNameRequired();` and keep the length check. Then `if (senderEmail is null && collection.RequireEmail) throw ForSenderEmailRequired();`. When `senderEmail is not null`: the length check (existing), then `if (!IsValidEmail(senderEmail)) throw ForSenderEmailInvalid();`. Add `using System.Net.Mail;` and a private static `IsValidEmail` (snippet below). Update the class `<summary>` (US-026-02 line, null name → "Anonymous" at render, null email → no contributor email) and the `<exception cref="CollectionValidationException">` text on `Handle`.
3. **Unit tests.** `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs`. Note: the fixture's `Collection` has `RequireName = RequireEmail = false` (entity defaults; `Collection.cs:49-52`), so the existing facts are unaffected. New facts:
   - `NameAndEmailRequired_ValidEmail_StoresBoth_US026_02_AC1`: RequireName+RequireEmail, ("Bo", " Bo@Example.COM ") → entry "Bo" / "bo@example.com"; payload senderEmail "bo@example.com".
   - `OnlyNameRequired_NoEmail_StoredWithNullEmail_PayloadSenderEmailNull_US026_02_AC2_EC026_1`: RequireName only, ("Bo", null) → entry stored, `SenderEmail == null`; the serialized payload's `senderEmail` is `JsonValueKind.Null`.
   - `NameRequired_MissingOrBlank_IsValidationOnSenderName_NothingCopied` (theory null / "   "): field "senderName", `Store.Entries` empty, no copy recorded.
   - `NameNotRequired_Blank_StoredNull_AnonymousAtRender`.
   - `EmailRequired_Missing_IsValidationOnSenderEmail`.
   - `EmailInvalid_IsValidationOnSenderEmail_EC026_5` (theory: "not-an-email", "bo@", "Bo <bo@x.com>"; run once with RequireEmail true, once false).
   - `FilesRequiredCheckedBeforeName`: zero files + RequireName + null name → field "files".
   Verify: dotnet test on the application unit project, filtered to FullyQualifiedName~FinalizeSubmissionHandlerTests.
4. **Integration facts.** `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs`: add helper `SetFieldSetupAsync(bool requireName, bool requireEmail)` (mutate the tracked `_collection`, `SaveChangesAsync`, call it before `StartAsync`). No existing fact goes stale: every existing call already sends name "Bo" against the seeded RequireName=true (`:72`). New facts:
   - `RequiresNameAndEmail_ValidEmail_EntryStoredWithBoth` (AC 1): (true,true), `SubmitAsync("Bo", " Bo@Example.COM ", [1])` → 201; row "Bo" / "bo@example.com".
   - `RequiresOnlyName_NoEmail_EntryStored_EventHasNoSenderEmail` (AC 2, EC-026-1): defaults, `SubmitAsync("Bo", null, [1])` → 201; row `SenderEmail` null; `JsonSerializer.Serialize(envelope.Payload)` → `senderEmail` is Null.
   - `NameRequired_Blank_400OnSenderName_NoEntry`: `FinalizeAsync(Guid.NewGuid().ToString("n"), "  ", null, [(Guid.NewGuid().ToString("n"), "a.txt", 1)])` → 400, code VALIDATION, `errors[0].field == "senderName"`, 0 entries. Validation runs before the copy, so no staged blob is needed.
   - `EmailRequired_Missing_400OnSenderEmail` and `EmailInvalid_400OnSenderEmail_EC026_5` (same pattern, (true,true), email null / "not-an-email").
   - `NameOptional_NotGiven_StoredNull` ((false,false), `SubmitAsync(null, null, [1])` → 201, row `SenderName` null).
   Verify: dotnet test on the integration project, filtered to FullyQualifiedName~CollectionSubmissionEndpointTests.
5. **Web: pure validation.** `src/wa.web/src/features/collections/fieldSetup.ts`: export `type ContributorFieldError = 'required' | 'invalid'`, `interface ContributorErrors { name?: ContributorFieldError; email?: ContributorFieldError }`, and `validateContributor(setup, { name, email })`. Name: blank after trim + required → 'required'. Email: blank + required → 'required'; non-blank and `!validateAddress(trimmed.toLowerCase())` → 'invalid' (whether required or optional). `fieldSetup.test.ts` cases: each branch, an optional blank → `{}`, a padded valid email passes.
6. **Web: submission.** `submission.ts`: `buildSubmissionPayload` lowercases the email. `SubmissionOutcome` gains `{ kind: 'invalidField'; field: 'name' | 'email'; details?: string }`. `failureOutcome` reads the body once; on 400, `errors[0].field` `senderName` → 'name' and `senderEmail` → 'email'. In the finalize branch, `if (!transient && failure.kind !== 'invalidField') pending = null`. `submission.test.ts`: the existing payload test now expects a lowercased email (add `email: ' Bo@X.com '` → `'bo@x.com'`). New: finalize 400 `{code:'VALIDATION',status:400,errors:[{field:'senderEmail',message:'Enter a valid email address.'}]}` → `invalidField`/'email' with details, then a re-send finalizes the SAME draft (fetch called 3 times, no second draft POST).
7. **Web: page.** `CollectPage.tsx`: `errors` state `Partial<Record<'name' | 'email', string>>` (resolved text). Add `noValidate` on the form. In `send`, after the `sending` guard, run `validateContributor(phase.fieldSetup, { name, email })`. If it finds anything, set the mapped texts (name required → nameRequired; email required → emailRequired; invalid → emailInvalid), focus `#cp-name` or else `#cp-email`, and return **before** `submitToCollection`. On `invalidField`, set `errors[field] = outcome.details ?? i18n.t(field === 'email' ? 'collect.guest.emailInvalid' : 'collect.guest.nameRequired')`. Inputs: `aria-invalid`/`aria-describedby` when errored; onChange clears that key; email onBlur runs `validateContributor` and sets only an 'invalid' email error. Clear `errors` in `sendAnother`. The error `<p>` goes directly under its input.
   `src/wa.web/src/index.css` (after `.cp-field-mode`): `.cp-field-error` (margin 0, color = the danger token from styles/tokens.css, font-size `var(--fs-small)`; same as `.cp-problem`, index.css:1351-1355) and `.cp-field .cc-input[aria-invalid='true']` (border-color = the danger token).
   i18n: the 3 keys in all 8 `src/wa.web/src/core/i18n/locales/*.json` (translated; after collect.guest.optional).
   `CollectPage.test.tsx` new `describe('CollectPage required fields (US-026-02)')`:
   - email required + "not-an-email" → click Send → `#cp-email-error` "Enter a valid email address.", `aria-invalid="true"`, and **no** draft request (`urls` holds only the GET).
   - name required + blank → "Enter your name.", no draft.
   - email required + blank → "Enter your email.".
   - typing into the field clears its error.
   - email required + valid "Bo@Example.com" + name → the finalize body has senderName "Bo", senderEmail "bo@example.com" (AC 1, client half; read from `inits`).
   - email optional + empty → confirmation shows (AC 2, client half).
   - finalize 400 on senderEmail → the server text shows under the email field.
   The GET handler needs the setup and limits: `() => new Response(JSON.stringify({ title, description: null, limits: LIMITS, requireEmail: true }), { status: 200 })`.
   Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`, then `node ../../scripts/check-theme-tokens.mjs`, `node ../../scripts/check-contrast.mjs`, `node ../../scripts/check-telemetry-pii.mjs`.
8. **Gate + commit.** The AGENT.md §4 gate: domain, application and workers unit projects, the step 4 filtered integration run, the dotnet format verify-no-changes check on src/wa.slnx, then the web gate. One commit `feat: US-026-02 required contributor fields — server validation + inline client check`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.application/UseCases/Collections/CollectionValidationException.cs` | MODIFY | `ForSenderNameRequired`, `ForSenderEmailRequired`, `ForSenderEmailInvalid` |
| `src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs` | MODIFY | required name/email + email format checks before any copy; private `IsValidEmail`; docs |
| `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs` | MODIFY | step 3 facts |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | MODIFY | `SetFieldSetupAsync` + step 4 facts |
| `src/wa.web/src/features/collections/fieldSetup.ts` | MODIFY | `validateContributor` + error types |
| `src/wa.web/src/features/collections/fieldSetup.test.ts` | MODIFY | validateContributor cases |
| `src/wa.web/src/features/collections/submission.ts` | MODIFY | lowercase email; `invalidField` outcome; keep draft on sender-field 400 |
| `src/wa.web/src/features/collections/submission.test.ts` | MODIFY | lowercase expectation + invalidField/same-draft case |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | noValidate, pre-check before draft, inline errors, aria wiring |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | US-026-02 describe block |
| `src/wa.web/src/index.css` | MODIFY | `.cp-field-error`, invalid input border |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 3 keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | 3 keys (translated) |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | 3 keys (translated) |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | 3 keys (translated) |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | 3 keys (translated) |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | 3 keys (translated) |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | 3 keys (translated) |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | 3 keys (translated) |

**`FinalizeSubmissionHandler.cs:57-64`** (current) becomes:

```csharp
        if (request.Files.Count == 0 && collection.RequireFiles) throw CollectionValidationException.ForFilesRequired();

        var senderName = NormalizeText(request.SenderName);
        if (senderName is null && collection.RequireName) throw CollectionValidationException.ForSenderNameRequired();
        if (senderName is not null && senderName.Length > CollectionEntry.SenderNameMaxLength)
            throw CollectionValidationException.ForSenderNameTooLong();
        var senderEmail = NormalizeText(request.SenderEmail)?.ToLowerInvariant();
        if (senderEmail is null && collection.RequireEmail) throw CollectionValidationException.ForSenderEmailRequired();
        if (senderEmail is not null && senderEmail.Length > CollectionEntry.SenderEmailMaxLength)
            throw CollectionValidationException.ForSenderEmailTooLong();
        if (senderEmail is not null && !IsValidEmail(senderEmail)) throw CollectionValidationException.ForSenderEmailInvalid();
```

New private helper (beside `NormalizeText`):

```csharp
    /// <summary>EC-026-5: the same MailAddress rule as signup (no regex); the parsed address must equal the input, so the display-name form is refused.</summary>
    /// <param name="email">Trimmed, lower-cased address.</param>
    /// <returns>True when <paramref name="email"/> is a bare, valid address.</returns>
    private static bool IsValidEmail(string email)
    {
        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }
```

Context: the payload line `:160` stays as is (`senderEmail = entry.SenderEmail`, null when not given). The unit test reads it via `JsonSerializer.Serialize(envelope.Payload)`, as `Publishes_EntryCreated_ExactPayloadKeys_AndLogsCollectionSubmittedOnce` already does (`FinalizeSubmissionHandlerTests.cs:252-277`). Fixture: `f.Collection.RequireName/RequireEmail` are settable; `f.Run(draftId, name, email, files...)`; seed blobs with `f.Blobs.Seed(draft, file, size)`.

**`CollectionValidationException.cs:29-39`**: add the three factories after `ForSenderEmailTooLong`, in the same one-line style. The `Field` doc (`:10`) already lists `senderName`/`senderEmail`.

**`submission.ts:60-67`** `failureOutcome` (current):

```ts
async function failureOutcome(res: Response): Promise<SubmissionOutcome> {
  const problem = parseProblem(await res.json().catch(() => null))
  if (res.status === 422) return { kind: 'tooLarge', details: problem?.details }
  ...
```

Change to `const body: unknown = await res.json().catch(() => null)` and `parseProblem(body)`. On 400, read `(body as { errors?: { field?: unknown }[] } | null)?.errors?.[0]?.field`. The wire field error is `{ field, message }` (`ProblemFieldError`, `CollectionEndpoints.cs:130`); check how it serializes in the 400 assertion at `CollectionSubmissionEndpointTests.cs:318`, which reads `errors[0].field`. `details` comes from `problem?.details`. `:112-117`: `if (!transient && failure.kind !== 'invalidField') pending = null`. `:49-52` `buildSubmissionPayload`: `senderEmail: orNull(fields.email)?.toLowerCase() ?? null`.

**`CollectPage.tsx`**: the found-phase form is `:117-156`; the input block is `:138-146` (ids `cp-name`/`cp-email`, which US-025-03 facts depend on); `send` is `:95-110`; `sendAnother` is `:75-82`. `useRef` for the first invalid field is not needed: `document.getElementById` is fine, or keep two refs.

**`fieldSetup.ts`**: add `import { validateAddress } from '../sender/recipients'`. The parity test in `fieldSetup.test.ts:11` stays untouched.

**`CollectPage.test.tsx`** helpers to reuse: `stubFetch` (`:15-28`, returns `urls`/`inits`), `render`, `flush`, `typeInto` (`:174-180`), `fakeUploadDone` (`:182-186`), `submitHandlers` (`:188-192`, override `abcd2345` with a setup-carrying GET).

## 4. Open Questions / Risks

- **Optional-but-invalid email is rejected, not silently dropped.** The other reading of EC-026-5 ("normalized-or-empty") is to drop it, as `SendTransferHandler` drops invalid recipients (FR-002-6). Rejecting was chosen so a contributor never thinks they will get emails at an address that is stored as empty. The owner can flip this later; it is one line in the handler.
- **Client rule is stricter than the server** (`validateAddress` needs a dot in the domain; `MailAddress` accepts `bo@localhost`). The client blocks a few addresses the server would take, which is acceptable for a pre-flight. In the other direction, an address the client accepts but the server refuses comes back as `invalidField` and keeps the draft.
- **"Anonymous" is not rendered anywhere yet.** No current screen shows the sender name; US-027-01 owns the render and its i18n key.
- **T-046 must honour `senderEmail == null` → no contributor email.** The contract is recorded here and in the handler docs. Docs close-out should add "null when not given → no contributor email" to the TA-5.3 row (`docs/03-technical-architecture.md:655`) and the new 400 reasons (name/email required, email invalid) to TA-4.2 row 29 (`:547`).
- A guest who bypasses the client check still uploads before the finalize refuses. The draft carries no sender fields (FR-026-2 body is files only), so the server cannot refuse earlier without changing endpoint 28's shape, which is out of scope. The kept draft makes the corrected re-send cheap.
