import { describe, expect, it } from 'vitest'

import { readCollectorName } from './collectorName'

describe('readCollectorName (US-068-03)', () => {
  it('returns a name as it is', () => {
    expect(readCollectorName('Ana')).toBe('Ana')
  })

  it('trims the name', () => {
    expect(readCollectorName('  Ana ')).toBe('Ana')
  })

  it.each([undefined, null, 42, '', '   '])('returns null for %j', (value) => {
    expect(readCollectorName(value)).toBeNull()
  })
})
