import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

import { ALBUM_TITLE_MAX, normalizeTitle } from './albumText'

// Parity with the server constant: reads wa.domain/Album.cs, same precedent as collectionText.test.ts.
const ALBUM_CS = readFileSync(new URL('../../../../wa.domain/Album.cs', import.meta.url), 'utf8')

describe('albumText (US-034-01)', () => {
  it('cap mirrors Album.TitleMaxLength', () => {
    expect(Number(/TitleMaxLength = (\d+);/.exec(ALBUM_CS)?.[1])).toBe(ALBUM_TITLE_MAX)
  })

  it('normalizeTitle collapses CR/LF runs and trims', () => {
    expect(normalizeTitle('  Summer\r\n\nholiday ')).toBe('Summer holiday')
    expect(normalizeTitle(' \n ')).toBe('')
  })
})
