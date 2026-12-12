# CHORE-bad-request-body — review round 1

PR #908, issue #906. Verdict: **FAIL** (1 major).

## Findings

1. **[major] `src/wa.api/Middleware/GlobalErrorMiddleware.cs:38`: a body-read timeout (408) becomes a final 400.**
   - The catch takes every `BadHttpRequestException`, including Kestrel's 408 (request body arrives too slowly). That is a network failure, not an unreadable body.
   - The web client retries `>= 500` and 408 and keeps the draft (`src/wa.web/src/features/landing/sendTransfer.ts:134`, `src/wa.web/src/features/collections/submission.ts:173`); on any other 4xx it forgets the draft. A finalize call that stalls after a multi-GB upload would force the user to upload everything again. Reproduced on real Kestrel in Production.
   - **Done when:** the catch has the filter `when (unreadable.StatusCode != StatusCodes.Status408RequestTimeout)`, so a 408 falls through to the generic catch and stays 500 INTERNAL, as before this change. A short comment at the filter states why (transient; the client must be able to retry).
   - **Test:** in `tests/wa.api.integration/GlobalErrorMiddlewareTests.cs` remove `[InlineData(408)]` from `BadHttpRequestException_Returns400Validation_WarningOnly` and add a fact asserting that a `BadHttpRequestException` with status 408 answers 500 with code `INTERNAL` and is logged at Error level. Run it before the source change: it must fail.

## AC coverage

| AC | Result |
|---|---|
| AC-1 | covered: typed rows of `UnreadableBodyTests` |
| AC-2 | covered: same theory, Production rows |
| AC-3 | covered; also checked in the logs of a real Kestrel host |
| AC-4 | covered, except the 408 case above |
| AC-5 | covered |

## Gates

`verify_plan.py --done` clean; new tests 84/84 on the branch, 74 of 84 fail on develop; CI green (the integration job is skipped on develop PRs).
