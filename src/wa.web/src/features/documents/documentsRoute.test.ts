import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it, vi } from 'vitest'

import { documentTrackingUrl, matchDocumentTrackingPath, matchFinalPartyPath, matchNewDocumentPath, matchSignerPath, NEW_DOCUMENT_PATH } from './documentsRoute'

const LINK_ID_CS = fileURLToPath(new URL('../../../../wa.domain/ValueObjects/LinkId.cs', import.meta.url))

describe('matchNewDocumentPath (US-030-01)', () => {
  it('matches only the exact path', () => {
    expect(matchNewDocumentPath(NEW_DOCUMENT_PATH)).toBe(true)
    expect(matchNewDocumentPath('/documents/new/')).toBe(false)
    expect(matchNewDocumentPath('/documents')).toBe(false)
  })
})

describe('matchDocumentTrackingPath (US-030-01)', () => {
  it('returns the link id', () => {
    expect(matchDocumentTrackingPath('/sign/abcd2345')).toBe('abcd2345')
  })

  it('still rejects the signer path', () => {
    expect(matchDocumentTrackingPath(`/sign/abcd2345/sign/${'a'.repeat(64)}`)).toBeNull()
  })

  it.each(['/sign/ABCD2345', '/sign/abcd234', '/sign/abcd23456', '/sign/abcd2345/', '/sign/abcd2345/sign/token', '/signs/abcd2345'])('rejects %s', (p) => {
    expect(matchDocumentTrackingPath(p)).toBeNull()
  })

  it('routes every character LinkId.cs mints (drift guard)', () => {
    const charset = readFileSync(LINK_ID_CS, 'utf8').match(/public const string Charset = "([^"]+)"/)?.[1] ?? ''
    expect(charset).not.toBe('')
    for (const c of charset) {
      const id = `${c}${'a'.repeat(7)}`
      expect(matchDocumentTrackingPath(`/sign/${id}`), id).toBe(id)
    }
  })

  it('builds the tracking url', () => {
    vi.stubGlobal('window', { location: { origin: 'https://example.test' } })
    expect(documentTrackingUrl('abcd2345')).toBe('https://example.test/sign/abcd2345')
    vi.unstubAllGlobals()
  })
})

describe('matchSignerPath (US-031-04)', () => {
  const token = `${'aB3_-'.repeat(12)}wxyz`

  it('returns the link id and the token', () => {
    expect(token).toHaveLength(64)
    expect(matchSignerPath(`/sign/abcd2345/sign/${token}`)).toEqual({ linkId: 'abcd2345', token })
  })

  it.each([
    ['a 63-char token', `/sign/abcd2345/sign/${'a'.repeat(63)}`],
    ['a 65-char token', `/sign/abcd2345/sign/${'a'.repeat(65)}`],
    ['an uppercase link id', `/sign/ABCD2345/sign/${'a'.repeat(64)}`],
    ['a trailing slash', `/sign/abcd2345/sign/${'a'.repeat(64)}/`],
    ['the tracking path', '/sign/abcd2345'],
    ['a bad token character', `/sign/abcd2345/sign/${'a'.repeat(63)}!`],
  ])('rejects %s', (_label, p) => {
    expect(matchSignerPath(p)).toBeNull()
  })
})

describe('matchFinalPartyPath (US-033-02)', () => {
  const token = `${'aB3_-'.repeat(12)}wxyz`

  it('returns the link id and the token', () => {
    expect(matchFinalPartyPath(`/sign/abcd2345/final/${token}`)).toEqual({ linkId: 'abcd2345', token })
  })

  it.each([
    ['a 63-char token', `/sign/abcd2345/final/${'a'.repeat(63)}`],
    ['the signer path', `/sign/abcd2345/sign/${'a'.repeat(64)}`],
    ['a bad link id', `/sign/ABCD2345/final/${'a'.repeat(64)}`],
    ['a trailing slash', `/sign/abcd2345/final/${'a'.repeat(64)}/`],
  ])('rejects %s', (_label, p) => {
    expect(matchFinalPartyPath(p)).toBeNull()
  })

  it('is not a signer path', () => {
    expect(matchSignerPath(`/sign/abcd2345/final/${token}`)).toBeNull()
  })
})
