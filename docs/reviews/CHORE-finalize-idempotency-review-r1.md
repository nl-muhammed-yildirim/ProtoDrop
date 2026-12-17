# CHORE-finalize-idempotency — review round 1 (PR #922, HEAD 9f446d1)

**Verdict:** FAIL — 1 minor finding (docs only). Code, tests and gates clean.

## Findings
1. **[minor] `docs/03-technical-architecture.md:518` (TA-4.1.5).**
   - Wrong: the paragraph covers collection submission finalize (#29) too, but says "finalize and send write their completed wire-form row in their own transaction". The collection submission handler writes no key row; it relies on the middleware store only. The paragraph also says only "a non-2xx outcome or an exception releases the claim", but the code also releases when a 2xx could not be stored (`IdempotencyMiddleware.cs`, finally block in `RunClaimedAsync`).
   - Done looks like: the text says transfer finalize (#2) and send write their completed wire-form row in their own transaction, and collection submission finalize (#29) relies on the middleware store only; and the release clause reads "a non-2xx outcome, an exception, or a 2xx whose store failed releases the claim (only a pending row is ever deleted)".

## AC coverage
| Item | Result |
|---|---|
| a1 finalize replay after client gone | PASS (`IdempotencyMiddlewareReproTests`, `FinalizeEndpointTests.Finalize_Endpoint_KeyRowHoldsWireBody`) |
| a2 send replay after client gone | PASS (`IdempotencyMiddlewareReproTests`, `SendEndpointTests` replay + key-row facts, handler unit facts) |
| b transfer.created at least once | PASS (`SendTransferHandlerTests`, `OutboxRetryTests`, `WorkerServicesTests`) |
| c same-key lock | PASS (repro facts, `IdempotencyStoreTests`) |
| collection submission path | PASS (`CollectionSubmissionEndpointTests`) |
| no-header path | PASS |

## Gates
verify_plan --done CLEAN; domain 358/358; application 1129/1129; workers 128/128; dotnet format clean; PII check + selftest pass; integration not re-run (coder: 11 classes 160/160 on this HEAD); CI all green (integration skipped for PRs into develop).
