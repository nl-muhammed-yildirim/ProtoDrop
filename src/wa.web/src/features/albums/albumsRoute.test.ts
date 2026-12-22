import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

import { matchAlbumPath } from './albumsRoute'

const LINK_ID_CS = fileURLToPath(new URL('../../../../wa.domain/ValueObjects/LinkId.cs', import.meta.url))

describe('matchAlbumPath (US-034-02)', () => {
  it('returns the link id', () => {
    expect(matchAlbumPath('/album/abcd2345')).toBe('abcd2345')
  })

  it.each(['/album/ABCD2345', '/album/abcd234', '/album/abcd23456', '/album/abcd2345/', '/albums/abcd2345', '/albums/new'])('rejects %s', (p) => {
    expect(matchAlbumPath(p)).toBeNull()
  })

  it('routes every character LinkId.cs mints (drift guard)', () => {
    const charset = readFileSync(LINK_ID_CS, 'utf8').match(/public const string Charset = "([^"]+)"/)?.[1] ?? ''
    expect(charset).not.toBe('')
    for (const c of charset) {
      const id = `${c}${'a'.repeat(7)}`
      expect(matchAlbumPath(`/album/${id}`), id).toBe(id)
    }
  })
})
