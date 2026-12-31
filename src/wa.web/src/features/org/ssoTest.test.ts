import { describe, expect, it } from 'vitest'

import { SSO_OUTCOMES, SSO_TEST_MESSAGE_TYPE, outcomeFromSearch, parseSsoOutcome, ssoOutcomeKey, ssoTestStartUrl } from './ssoTest'

describe('ssoTest (T-038-01)', () => {
  it('parses the four outcomes and nothing else', () => {
    for (const o of SSO_OUTCOMES) expect(parseSsoOutcome(o)).toBe(o)
    for (const bad of ['', 'OK', 'not_entitled', 'x', null, undefined, 3]) expect(parseSsoOutcome(bad)).toBeNull()
  })

  it('reads the outcome from a search string', () => {
    expect(outcomeFromSearch('?outcome=bad_token')).toBe('bad_token')
    expect(outcomeFromSearch('?outcome=zzz')).toBeNull()
    expect(outcomeFromSearch('')).toBeNull()
  })

  it('has one text key per outcome, no raw code', () => {
    const keys = SSO_OUTCOMES.map(ssoOutcomeKey)
    expect(new Set(keys).size).toBe(4)
    for (const k of keys) expect(k.startsWith('org.security.outcome')).toBe(true)
  })

  it('builds the start URL in test mode with an encoded slug', () => {
    const u = ssoTestStartUrl('acme-files')
    expect(u.endsWith('/auth/sso/oidc/acme-files/start?mode=test')).toBe(true)
    expect(ssoTestStartUrl('a b')).toContain('a%20b')
  })

  it('has a stable message type', () => {
    expect(SSO_TEST_MESSAGE_TYPE).toBe('wa.sso.test')
  })
})
