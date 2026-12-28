// @vitest-environment jsdom
import { afterEach, describe, expect, it } from 'vitest'

import { captureInviteToken, clearInviteToken, heldInviteToken } from './inviteToken'

afterEach(() => {
  clearInviteToken()
  window.history.replaceState(null, '', '/')
})

describe('inviteToken (T-040-02-02)', () => {
  it('holds the token and strips the address', () => {
    window.history.replaceState(null, '', '/orgs/invite?token=ab%2Bc%3D')
    captureInviteToken()
    expect(heldInviteToken()).toBe('ab+c=')
    expect(window.location.search).toBe('')
    expect(window.location.pathname).toBe('/orgs/invite')
    expect(window.location.href).not.toContain('token')
  })

  it('maps a space back to plus', () => {
    window.history.replaceState(null, '', '/orgs/invite?token=ab+c')
    captureInviteToken()
    expect(heldInviteToken()).toBe('ab+c')
  })

  it('is idempotent: a second call keeps the token', () => {
    window.history.replaceState(null, '', '/orgs/invite?token=abc')
    captureInviteToken()
    captureInviteToken()
    expect(heldInviteToken()).toBe('abc')
  })

  it('ignores other paths and leaves the URL alone', () => {
    window.history.replaceState(null, '', '/other?token=abc')
    captureInviteToken()
    expect(heldInviteToken()).toBeNull()
    expect(window.location.search).toBe('?token=abc')
  })

  it('ignores a missing or empty token', () => {
    window.history.replaceState(null, '', '/orgs/invite')
    captureInviteToken()
    expect(heldInviteToken()).toBeNull()
    window.history.replaceState(null, '', '/orgs/invite?token=')
    captureInviteToken()
    expect(heldInviteToken()).toBeNull()
  })

  it('clear forgets the token', () => {
    window.history.replaceState(null, '', '/orgs/invite?token=abc')
    captureInviteToken()
    clearInviteToken()
    expect(heldInviteToken()).toBeNull()
  })
})
