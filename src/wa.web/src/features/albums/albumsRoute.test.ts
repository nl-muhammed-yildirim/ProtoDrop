import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

import { albumDetailPath, matchAlbumDetailPath, matchAlbumPath, matchContributePath, matchNewAlbumPath } from './albumsRoute'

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

describe('matchContributePath and matchAlbumDetailPath (US-036-01)', () => {
  const token = 'Ab-_'.repeat(16)
  const id = '0123456789abcdef0123456789abcdef'

  it('returns the link id and the token, or the album id', () => {
    expect(matchContributePath(`/album/abcd2345/contribute/${token}`)).toEqual({ linkId: 'abcd2345', token })
    expect(matchAlbumDetailPath(`/albums/${id}`)).toBe(id)
  })

  it.each([`/album/abcd2345/contribute/${token}a`, `/album/abcd2345/contribute/${token.slice(1)}`, `/album/ABCD2345/contribute/${token}`, '/album/abcd2345/contribute/', '/album/abcd2345'])('contribute rejects %s', (p) => {
    expect(matchContributePath(p)).toBeNull()
  })

  it.each(['/albums/new', `/albums/${id}a`, `/albums/${id.toUpperCase()}`, `/albums/${id}/`, `/album/${id}`])('detail rejects %s', (p) => {
    expect(matchAlbumDetailPath(p)).toBeNull()
  })

  it('leaves the existing album paths alone and builds the detail path from a dashed id', () => {
    expect(matchAlbumPath(`/album/abcd2345/contribute/${token}`)).toBeNull()
    expect(matchNewAlbumPath('/albums/new')).toBe(true)
    expect(albumDetailPath('01234567-89AB-CDEF-0123-456789abcdef')).toBe(`/albums/${id}`)
  })
})
