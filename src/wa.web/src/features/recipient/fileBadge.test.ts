import { describe, expect, it } from 'vitest'

import { fileBadge } from './fileBadge'

describe('fileBadge (T-063-02-01, D9)', () => {
  it('upper-cases a short extension', () => {
    expect(fileBadge('a.zip')).toBe('ZIP')
    expect(fileBadge('Movie.Mp4')).toBe('MP4')
    expect(fileBadge('x.jpeg')).toBe('JPEG')
  })

  it('returns null without a usable extension', () => {
    expect(fileBadge('.env')).toBeNull()
    expect(fileBadge('README')).toBeNull()
    expect(fileBadge('x.backup')).toBeNull()
    expect(fileBadge('x.')).toBeNull()
  })

  it('handles a 255-char name', () => {
    expect(fileBadge('a'.repeat(251) + '.pdf')).toBe('PDF')
  })
})
