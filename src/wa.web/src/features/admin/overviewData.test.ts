import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { attentionItems, formatUpdatedAt, statusLabel, statusTone } from './overviewData'

describe('statusLabel (T-011-10)', () => {
  it('statusLabel_ReturnsCanonicalText_ForEveryStatusByte', () => {
    expect(statusLabel(0)).toBe('Draft')
    expect(statusLabel(1)).toBe('Active')
    expect(statusLabel(2)).toBe('Expired')
    expect(statusLabel(3)).toBe('Download limit reached')
    expect(statusLabel(4)).toBe('Deleted')
    expect(statusLabel(5)).toBe('Scheduled')
    expect(statusLabel(3)).toBe(i18n.t('admin.status.downloadLimit'))   // T-069-02-01: labels come from the locale keys.
  })

  it('statusLabel_UnknownByte_ReturnsStringifiedNumber_NeverThrows', () => {
    expect(statusLabel(99)).toBe('99')
    expect(statusLabel(-1)).toBe('-1')
  })

  it('statusTone_MapsActiveGreen_DownloadLimitAmber_OthersGray', () => {
    expect(statusTone(1)).toBe('green')
    expect(statusTone(3)).toBe('amber')
    expect(statusTone(0)).toBe('gray')
    expect(statusTone(2)).toBe('gray')
    expect(statusTone(4)).toBe('gray')
  })
})

describe('formatUpdatedAt (T-011-10)', () => {
  it('formatUpdatedAt_FormatsIsoInEnUsLocale', () => {
    const iso = '2026-11-05T14:30:00.000Z'
    const d = new Date(iso)
    const expected = `${d.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}, ${d.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' })}`
    expect(formatUpdatedAt(iso)).toBe(expected)
  })

  it('formatUpdatedAt_UnparseableIso_ReturnsFallback_NoThrow', () => {
    expect(formatUpdatedAt('not-a-date')).toBe('Unknown')
    expect(formatUpdatedAt('')).toBe('Unknown')
  })
})

describe('attentionItems (T-069-01-01)', () => {
  it('AttentionItems_AllThreeCounts_OrdersDlqFailedPending', () => {
    const items = attentionItems({ dlqCount: 3, emailsFailed7d: 2, emailPendingCount: 12 })
    expect(items.map((i) => i.kind)).toEqual(['dlq', 'failed', 'pending'])
    expect(items.map((i) => i.tone)).toEqual(['bad', 'bad', 'warn'])
    expect(items.map((i) => i.count)).toEqual([3, 2, 12])
  })

  it('AttentionItems_AllZero_ReturnsEmpty', () => {
    expect(attentionItems({ dlqCount: 0, emailsFailed7d: 0, emailPendingCount: 0 })).toEqual([])
  })

  it('AttentionItems_MissingNaNNegative_TreatedAsZero', () => {
    expect(attentionItems({} as never)).toEqual([])
    expect(attentionItems({ dlqCount: NaN, emailsFailed7d: -1, emailPendingCount: undefined } as never)).toEqual([])
  })

  it('AttentionItems_IgnoresAllTimeFailedTotal', () => {
    expect(attentionItems({ dlqCount: 0, emailsFailed7d: 0, emailPendingCount: 0, emailFailedTotal: 9 } as never)).toEqual([])
  })
})
