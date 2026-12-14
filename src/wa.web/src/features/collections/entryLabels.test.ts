import { beforeAll, describe, expect, it } from 'vitest'

import { setupI18nForTests } from '../../core/i18n/testSetup'
import { entryLabels } from './entryLabels'

beforeAll(async () => {
  await setupI18nForTests()
})

const row = (senderName: string | null, submittedAt: string): { senderName: string | null; submittedAt: string } => ({ senderName, submittedAt })

describe('entryLabels (EC-068-2.1)', () => {
  it('unique names stay plain; one anonymous row gives "Anonymous"', () => {
    expect(entryLabels([row('Maria', '2026-11-01T10:00:00Z'), row('Joe', '2026-11-01T10:01:00Z'), row(null, '2026-11-01T10:02:00Z')]))
      .toEqual(['Maria', 'Joe', 'Anonymous'])
  })

  it('two anonymous rows at different minutes get the submit time', () => {
    const labels = entryLabels([row(null, '2026-11-01T10:00:00Z'), row(null, '2026-11-01T11:30:00Z')])
    expect(labels[0]).not.toBe(labels[1])
    expect(labels[0]).toMatch(/^Anonymous, /)
    expect(labels[1]).toMatch(/^Anonymous, /)
  })

  it('three anonymous rows in one minute are numbered', () => {
    const labels = entryLabels([row(null, '2026-11-01T10:00:05Z'), row(null, '2026-11-01T10:00:20Z'), row(null, '2026-11-01T10:00:40Z')])
    expect(labels[0]).toMatch(/\(1\)$/)
    expect(labels[1]).toMatch(/\(2\)$/)
    expect(labels[2]).toMatch(/\(3\)$/)
  })

  it('the same person twice, also with other capitals: "Maria" and "maria " are told apart', () => {
    const labels = entryLabels([row('Maria', '2026-11-01T10:00:00Z'), row('maria ', '2026-11-02T10:00:00Z')])
    expect(labels[0]).not.toBe(labels[1])
    expect(labels[0]).toMatch(/^Maria, /)
    expect(labels[1]).toMatch(/^maria, /)
  })

  it('every label is unique for a mix of all of these', () => {
    const rows = [
      row('Maria', '2026-11-01T10:00:00Z'), row('maria', '2026-11-01T10:00:00Z'), row('Joe', '2026-11-01T10:00:00Z'),
      row(null, '2026-11-01T10:00:00Z'), row(null, '2026-11-01T10:00:30Z'), row(null, '2026-11-03T10:00:00Z'), row('Anonymous', '2026-11-04T10:00:00Z'),
    ]
    expect(new Set(entryLabels(rows)).size).toBe(rows.length)
  })
})
