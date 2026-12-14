import { formatDate } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'
import type { CollectionEntryDto } from './collectionEntries'

/** The sender as shown: the given name, or "Anonymous" (US-027-01). */
export function entryName(row: Pick<CollectionEntryDto, 'senderName'>): string {
  return row.senderName?.trim() || i18n.t('collect.dashboard.anonymous')
}

/** Submit time as shown in the row. */
export function submittedText(row: Pick<CollectionEntryDto, 'submittedAt'>): string {
  return formatDate(row.submittedAt, { month: 'short', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

/**
 * EC-068-2.1: one name per row for the accessible button names, different for every row on the page. A name that occurs once stays
 * plain; a repeated one gets its submit time, and rows that share that too get a number.
 */
export function entryLabels(rows: readonly Pick<CollectionEntryDto, 'senderName' | 'submittedAt'>[]): string[] {
  const names = rows.map(entryName)
  const timed = rows.map((row, i) => `${names[i]}, ${submittedText(row)}`)
  const twins = (values: string[], i: number): number[] => {
    const key = values[i].toLocaleLowerCase()
    return values.flatMap((v, j) => (v.toLocaleLowerCase() === key ? [j] : []))
  }
  return rows.map((_, i) => {
    if (twins(names, i).length === 1) return names[i]
    const same = twins(timed, i)
    return same.length === 1 ? timed[i] : `${timed[i]} (${same.indexOf(i) + 1})`
  })
}
