import { describe, expect, it } from 'vitest'

import { activeMeter, activeText, sentText, storageMeter, storageText } from './workspaceMeters'
import type { WorkspaceRow } from './workspacesApi'

const GB = 1024 ** 3
const row = (over: Partial<WorkspaceRow> = {}): WorkspaceRow => ({
  id: 'w1', name: 'General', plan: 'business', status: 'active', memberCount: 3, storageBytes: 5 * GB, activeTransfers: 2,
  storageAllowedBytes: 100 * GB, activeTransfersAllowed: 5, sentBytes30d: 0, sentCount30d: 0, limitsOverrides: {}, ...over,
})

describe('workspaceMeters (T-043-01-02)', () => {
  it('over limit reads "412 GB / 100 GB" with tone over', () => {
    const r = row({ storageBytes: 412 * GB })
    expect(storageText(r)).toBe('412 GB / 100 GB')
    expect(storageMeter(r).tone).toBe('over')
  })

  it('under limit is normal', () => {
    expect(storageMeter(row()).tone).toBe('normal')
  })

  it('no computed allowance shows the used size only', () => {
    const r = row({ storageAllowedBytes: null })
    expect(storageText(r)).toBe('5 GB')
    expect(storageMeter(r).unlimited).toBe(true)
  })

  it('active transfers: counts, unlimited when no cap', () => {
    expect(activeText(row())).toBe('2 / 5')
    expect(activeText(row({ activeTransfersAllowed: null }))).toBe('2 / unlimited')
    expect(activeMeter(row({ activeTransfers: 6 })).tone).toBe('over')
  })

  it('sent line: none, plural and singular', () => {
    expect(sentText(row())).toBe('No sends yet')
    expect(sentText(row({ sentBytes30d: 12.4 * GB, sentCount30d: 87 }))).toBe('Sent 12.4 GB · 87 transfers (30 d)')
    expect(sentText(row({ sentBytes30d: GB, sentCount30d: 1 }))).toBe('Sent 1 GB · 1 transfer (30 d)')
  })
})
