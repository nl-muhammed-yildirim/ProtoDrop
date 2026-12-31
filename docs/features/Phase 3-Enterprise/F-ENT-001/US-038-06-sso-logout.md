# US-038-06 — Sign out of my work session

**Feature:** F-ENT-001 — SSO | **Status:** pending

---

**Story:** As a member, I want my sign-out to end the work session, so that a shared computer doesn't keep me signed in.
**Actor:** Member (SSO sign-in).
**Goal:** one click, local session gone. The work account stays signed in (D-45).

## Preconditions

- Signed in via SSO (either provider).

## Happy path

1. Avatar menu → **Sign out** (same control as local sessions — no separate button).
2. Local `wa.session` cookie cleared immediately (TA-9.1).
3. No IdP logout (D-45): the work account stays signed in. The help line under the button says so.

## Alternative flows

- **Work account:** not signed out by this action (D-45, owner option B). No telemetry is emitted for it.
- **Local session:** no IdP leg at all (we can't know the IdP from a password login — documented).

## Acceptance criteria

```gherkin
Given I am signed in via SSO
When I sign out
Then my session cookie is cleared and the landing page shows "Sign in"
And the help line says signing out here does not sign me out of my work account
```

## Edge cases

- Double-click / back-button after sign-out → no error, just re-rendered sign-in screen (cookie already gone; nothing else to undo).
- Session still rolling (30 d) but user closed the browser → cookie survives on the machine; "Sign out" is the only explicit kill (same as local accounts — no new mechanic).

## UI notes

- No new UI: the existing sign-out control covers both. Help line under the button (account menu, `--fs-tiny`, shown to org members only): "Signing out here doesn't sign you out of your work account." (honest best-effort copy)

## Technical notes

- `POST /auth/logout` (TA-4.2 #12) is unchanged: it clears `wa.session` and `wa.sso.link`. No IdP leg (D-45). No `IdpConfig.LogoutUrl` use.
- No new telemetry for sign-out.
- No new endpoint; the dedicated `POST /api/v1/auth/sso/{orgSlug}/logout` (47) exists for the "force full logout" admin action, not the user path.

## Links

- Feature: `ENT-001-sso.md` (FR-038-6, AC-038-5)
- Architecture: TA-9.1, TA-9.3
- Related: US-038-02 (the sign-in this unwinds)
