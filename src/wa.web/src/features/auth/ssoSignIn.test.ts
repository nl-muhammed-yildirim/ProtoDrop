import { describe, expect, it } from 'vitest'

import { parseSsoSignIn, SSO_SIGN_IN_OUTCOMES, ssoOutcomeKey, ssoSignInStartUrl } from './ssoSignIn'

describe('parseSsoSignIn', () => {
  it('reads org and a known outcome', () => {
    expect(parseSsoSignIn('?org=acme-sso&sso=link_required')).toEqual({ org: 'acme-sso', outcome: 'link_required' })
  })

  it('gives null for missing, unknown and malformed values', () => {
    expect(parseSsoSignIn('')).toEqual({ org: null, outcome: null })
    expect(parseSsoSignIn('?sso=whatever')).toEqual({ org: null, outcome: null })
    expect(parseSsoSignIn('?org=Evil/../x')).toEqual({ org: null, outcome: null })
    expect(parseSsoSignIn('?org=-bad')).toEqual({ org: null, outcome: null })
  })

  it('accepts every outcome of the closed set', () => {
    for (const o of SSO_SIGN_IN_OUTCOMES) expect(parseSsoSignIn(`?sso=${o}`).outcome).toBe(o)
  })
})

describe('ssoSignInStartUrl', () => {
  it('points at the member start route, slug encoded', () => {
    expect(ssoSignInStartUrl('acme')).toMatch(/\/auth\/sso\/oidc\/acme\/start$/)
  })
})

describe('ssoOutcomeKey', () => {
  it('maps every outcome to an auth.sso key', () => {
    for (const o of SSO_SIGN_IN_OUTCOMES) expect(ssoOutcomeKey(o)).toMatch(/^auth\.sso\.\w+$/)
  })
})
