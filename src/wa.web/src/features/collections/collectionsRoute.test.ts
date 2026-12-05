import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

import { collectionDashboardPath, isResubmit, matchCollectionDashboardPath, matchCollectPath, matchNewCollectionPath, NEW_COLLECTION_PATH } from './collectionsRoute'

const LINK_ID_CS = fileURLToPath(new URL('../../../../wa.domain/ValueObjects/LinkId.cs', import.meta.url))

function linkIdCsCharset(): string {
  const m = readFileSync(LINK_ID_CS, 'utf8').match(/public const string Charset = "([^"]+)"/)
  return m?.[1] ?? ''
}

describe('collectionsRoute (US-025-01)', () => {
  it('matches exactly /collections/new', () => {
    expect(NEW_COLLECTION_PATH).toBe('/collections/new')
    expect(matchNewCollectionPath('/collections/new')).toBe(true)
  })

  it.each(['/', '/collections', '/collections/new/', '/collections/new/x', '/files', '/collections/NEW'])('rejects %s', (p) => {
    expect(matchNewCollectionPath(p)).toBe(false)
  })
})

describe('matchCollectPath (US-025-02)', () => {
  it('routes every character LinkId.cs mints (drift guard)', () => {
    const charset = linkIdCsCharset()
    expect(charset).not.toBe('')
    for (const c of charset) {
      const id = `${c}${'a'.repeat(7)}`
      expect(matchCollectPath(`/collect/${id}`), id).toBe(id)
    }
  })

  it('rejects characters outside the charset (i/l/o/u + uppercase)', () => {
    for (const c of 'ilouABCDEFGHIJKLMNOPQRSTUVWXYZ') {
      expect(matchCollectPath(`/collect/${c}${'a'.repeat(7)}`), c).toBeNull()
    }
  })

  it.each(['/collect/abcd234', '/collect/abcd23456', '/collect/abcd2345/x', '/collect/', '/collect', '/collect/abcd2345/', '/t/abcd2345', '/collections/new'])('rejects %s', (p) => {
    expect(matchCollectPath(p)).toBeNull()
  })
})

describe('matchCollectionDashboardPath (US-027-01)', () => {
  const id = '0123456789abcdef0123456789abcdef'

  it('matches a 32-hex id and round-trips through the path builder', () => {
    expect(matchCollectionDashboardPath(`/collections/${id}`)).toBe(id)
    expect(collectionDashboardPath(id)).toBe(`/collections/${id}`)
  })

  it.each(['/collections/new', `/collections/${id.toUpperCase()}`, `/collections/${id.slice(1)}`, `/collections/${id}/`, `/collections/${id}x`, '/collections'])('rejects %s', (p) => {
    expect(matchCollectionDashboardPath(p)).toBeNull()
  })

  it('leaves /collections/new matching the create screen', () => {
    expect(matchNewCollectionPath('/collections/new')).toBe(true)
  })
})

describe('isResubmit (US-029-03)', () => {
  it.each(['?resubmit', '?resubmit=', '?a=1&resubmit'])('true for %s', (q) => {
    expect(isResubmit(q)).toBe(true)
  })

  it.each(['', '?resub', '?x=resubmit'])('false for "%s"', (q) => {
    expect(isResubmit(q)).toBe(false)
  })
})
