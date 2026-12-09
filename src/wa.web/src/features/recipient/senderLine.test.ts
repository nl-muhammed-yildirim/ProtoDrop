import { describe, expect, it } from 'vitest'

import { ANONYMOUS_SENDER, formatSenderLine, senderHeadline } from './senderLine'

describe('formatSenderLine (F-PRF-001 US-021-03)', () => {
  it('puts the person first and the org second (AC-021-2)', () => {
    expect(formatSenderLine('Anna', 'Studio Nova')).toBe('Anna · Studio Nova')
  })

  it('shows only the person when the org is not set', () => {
    expect(formatSenderLine('Anna', null)).toBe('Anna')
  })

  it('shows only the org when the person is blank, with no dangling separator', () => {
    expect(formatSenderLine('', 'Studio Nova')).toBe('Studio Nova')
    expect(formatSenderLine('   ', 'Studio Nova')).toBe('Studio Nova')
  })

  it('falls back to Anonymous when both parts are blank', () => {
    expect(formatSenderLine('', null)).toBe(ANONYMOUS_SENDER)
    expect(formatSenderLine('', '  ')).toBe('Anonymous')
  })

  it('trims both parts', () => {
    expect(formatSenderLine('  Anna ', ' Studio Nova ')).toBe('Anna · Studio Nova')
  })
})

describe('senderHeadline (T-063-02-01, EC-063-2.1)', () => {
  it('keeps person and org separate', () => {
    expect(senderHeadline('Anna', 'Studio Nova')).toEqual({ name: 'Anna', orgLine: 'Studio Nova' })
  })

  it('shows only the person when no org', () => {
    expect(senderHeadline('Anna', null)).toEqual({ name: 'Anna', orgLine: null })
  })

  it('moves the org into the headline when the person is blank', () => {
    expect(senderHeadline('', 'Studio Nova')).toEqual({ name: 'Studio Nova', orgLine: null })
  })

  it('treats Anonymous with no org as no sender', () => {
    expect(senderHeadline('Anonymous', null)).toEqual({ name: null, orgLine: null })
  })

  it('trims both parts', () => {
    expect(senderHeadline('  Anna ', ' Studio Nova ')).toEqual({ name: 'Anna', orgLine: 'Studio Nova' })
  })
})
