# US-038-04 — Require SSO for my org

**Feature:** F-ENT-001 — SSO | **Status:** pending

---

**Story:** As an org admin, I want to require the work account, so that local passwords can't be the back door.
**Actor:** OrgAdmin.
**Goal:** flip a switch, and members' local logins stop working.

## Preconditions

- SSO connected (US-038-01/03); at least one member.

## Happy path

1. Security card → **Enforced** toggle → confirm modal: "Members will no longer be able to sign in with their password. Your organization account becomes the only way in."
2. Save → `IdpConfig.Enforced = 1` (audited `sso.config_changed`).
3. Next local password login by a member → `SSO_ENFORCED` → screen shows only the org sign-in button.

## Alternative flows

- **Remove SSO:** confirm modal warns "Enforcement turns off automatically" → `Enforced` cleared in the same transaction.
- **Admin grace (owner decision DECISION-1 A, 2026-12-31):** enforcement applies to members only; an `OrgAdmin` keeps local password and magic-link login as break-glass, so an admin can turn enforcement off if Entra breaks. The original "admins are also enforced" wording is superseded by this decision.

## Acceptance criteria

```gherkin
Given enforcement is on
When a member submits their local password
Then SSO_ENFORCED is returned
And the organization sign-in button is the only path shown

Given I remove the IdP config
Then enforcement is off
And no partial state remains (single transaction)
```

## Edge cases

- Member mid-session: existing cookie keeps working until expiry (rolling 30 d) — enforcement bites at next sign-in (documented, no forced logout in Phase 3).
- SCIM-provisioned user with no SSO entitlement → enforced + not entitled → dead end; UI names the admin to contact (EC from US-038-05).

## UI notes

- Toggle with `--warning` chip preview in the confirm modal: "{n} members have not signed in with their organization account yet" (owner decision DECISION-6 A, 2026-12-31). The count is live: active members whose `AppUser.ExternalId` is null or has another org's prefix, OrgAdmins excluded. The audit log holds no login rows, so "recent local logins" is not used.
- State chip on the card row: "enforced" (blue) when on.

## Technical notes

- `SaveIdpConfigCommand` partial update; audit entry `details: { enforced: true }`.
- Login endpoint (TA-4.2 #9) consults `IdpConfig.Enforced` when the email resolves to an org member — one extra index seek (`AppUser.PrimaryOrgId` → `IdpConfig`), cached 30 s with the plan cache (TA-3.4 pattern).

## Links

- Feature: `ENT-001-sso.md` (FR-038-5, AC-038-3)
- Architecture: TA-9.2 (AuthZ unchanged — enforcement is sign-in only)
- Related: US-038-02 (sign-in), F-ENT-003 (org membership is the scope)
