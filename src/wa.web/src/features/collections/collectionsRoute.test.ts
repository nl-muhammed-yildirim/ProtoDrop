import { describe, expect, it } from 'vitest'

import { matchNewCollectionPath, NEW_COLLECTION_PATH } from './collectionsRoute'

describe('collectionsRoute (US-025-01)', () => {
  it('matches exactly /collections/new', () => {
    expect(NEW_COLLECTION_PATH).toBe('/collections/new')
    expect(matchNewCollectionPath('/collections/new')).toBe(true)
  })

  it.each(['/', '/collections', '/collections/new/', '/collections/new/x', '/files', '/collections/NEW'])('rejects %s', (p) => {
    expect(matchNewCollectionPath(p)).toBe(false)
  })
})
