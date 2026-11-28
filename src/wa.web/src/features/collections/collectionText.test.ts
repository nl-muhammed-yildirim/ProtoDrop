import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

import { COLLECTION_DESCRIPTION_MAX, COLLECTION_TITLE_MAX, normalizeDescription, normalizeTitle } from './collectionText'

// Parity with the server constants (D-23): reads wa.domain/Collection.cs, same precedent as recipientRoute.test.ts.
const COLLECTION_CS = readFileSync(new URL('../../../../wa.domain/Collection.cs', import.meta.url), 'utf8')

describe('collectionText (US-025-01)', () => {
  it('caps mirror Collection.TitleMaxLength / DescriptionMaxLength', () => {
    expect(Number(/TitleMaxLength = (\d+);/.exec(COLLECTION_CS)?.[1])).toBe(COLLECTION_TITLE_MAX)
    expect(Number(/DescriptionMaxLength = (\d+);/.exec(COLLECTION_CS)?.[1])).toBe(COLLECTION_DESCRIPTION_MAX)
  })

  it('normalizeTitle turns each CR/LF run into one space (EC-025-3)', () => {
    expect(normalizeTitle('Client\r\nonboarding')).toBe('Client onboarding')
    expect(normalizeTitle('a\n\n\r\rb\r\nc')).toBe('a b c')
  })

  it('normalizeTitle returns empty for whitespace-only input and keeps emojis', () => {
    expect(normalizeTitle('  \n ')).toBe('')
    expect(normalizeTitle('Photos \u{1F4F8}\u{1F680}')).toBe('Photos \u{1F4F8}\u{1F680}')
  })

  it('normalizeDescription maps CRLF/CR to LF and whitespace-only to null', () => {
    expect(normalizeDescription('one\r\ntwo\rthree')).toBe('one\ntwo\nthree')
    expect(normalizeDescription('  \r\n ')).toBeNull()
  })
})
