import { afterEach, beforeEach, describe, expect, it } from 'vitest'

import { formatBytes } from './formatBytes'
import { checkLimits, getGuestLimits, getMaxEmails, getPersonalMaxEmails, getPlanLimits, limitMessage, resetPlanLimits, setMaxEmails, setPlanLimits, setWorkspaceLimits } from './planLimits'

// Free-plan seed (LimitsRecord.LimitsJson), the only values this module's default carries.
const FREE_MAX_TRANSFER = 5368709120 // 5 GB — MAX_TRANSFER_SIZE free.
const FREE_MAX_FILE = 5368709120      // 5 GB — MAX_SINGLE_FILE free (= transfer size for all plans).

beforeEach(() => {
  resetPlanLimits()
})

afterEach(() => {
  resetPlanLimits()
})

describe('planLimits module', () => {
  it('defaults to the Free guest limits (US-001-03)', () => {
    expect(getPlanLimits()).toEqual({ maxTransferSize: FREE_MAX_TRANSFER, maxSingleFile: FREE_MAX_FILE, retentionDays: 7 })
  })

  it('setPlanLimits swaps in a real per-user source without literals elsewhere', () => {
    setPlanLimits({ maxTransferSize: 21474836480, maxSingleFile: 21474836480, retentionDays: 30 }) // Pro seed.
    expect(getPlanLimits().maxTransferSize).toBe(21474836480)
  })
})

describe('workspace overlay (T-040-04-02)', () => {
  const ORG = { maxTransferSize: 107374182400, maxSingleFile: 107374182400, retentionDays: 90 }

  it('overlay wins over the personal limits; null restores them', () => {
    setPlanLimits({ maxTransferSize: 21474836480, maxSingleFile: 21474836480, retentionDays: 30 })
    setWorkspaceLimits({ limits: ORG, maxEmails: 200 })
    expect(getPlanLimits()).toEqual(ORG)
    expect(getMaxEmails()).toBe(200)
    setWorkspaceLimits(null)
    expect(getPlanLimits().maxTransferSize).toBe(21474836480)
    expect(getMaxEmails()).toBe(20)
  })

  it('resetPlanLimits clears the overlay', () => {
    setWorkspaceLimits({ limits: ORG, maxEmails: 200 })
    resetPlanLimits()
    expect(getPlanLimits().maxTransferSize).toBe(FREE_MAX_TRANSFER)
  })
})

describe('getMaxEmails (AC-064-2.3)', () => {
  it('defaults to the Free MAX_EMAILS and resetPlanLimits restores it', () => {
    expect(getMaxEmails()).toBe(20)
    setMaxEmails(100)
    expect(getMaxEmails()).toBe(100)
    resetPlanLimits()
    expect(getMaxEmails()).toBe(20)
  })
})

describe('getGuestLimits (T-062-02-01)', () => {
  it('is the Free plan plus the lifecycle constants and ignores setPlanLimits', () => {
    const expected = { ...getPlanLimits(), graceDays: 3, maxDownloads: 100, maxZipSize: 4294967296 }
    expect(getGuestLimits()).toEqual(expected)
    setPlanLimits({ maxTransferSize: 21474836480, maxSingleFile: 21474836480, retentionDays: 30 })
    expect(getGuestLimits()).toEqual(expected)
  })
})

describe('checkLimits (pure arithmetic on staged sizes)', () => {
  it('flags a total over the transfer limit', () => {
    const r = checkLimits([{ id: 'a', size: FREE_MAX_TRANSFER }, { id: 'b', size: 1 }], getPlanLimits())
    expect(r.overTotal).toBe(true)
    expect([...r.overFileIds]).toEqual([]) // each file is exactly at the limit.
  })

  it('flags a single oversized row by id (free plan: per-file = transfer, so total is over too)', () => {
    const r = checkLimits([{ id: 'big', size: FREE_MAX_FILE + 1 }], getPlanLimits())
    expect(r.overTotal).toBe(true) // big alone already exceeds the equal transfer limit.
    expect([...r.overFileIds]).toEqual(['big'])
  })

  it('accepts exactly-at-limit sizes (boundary: >, not >=)', () => {
    const r = checkLimits(
      [{ id: 'a', size: FREE_MAX_TRANSFER / 2 }, { id: 'b', size: FREE_MAX_TRANSFER / 2 }],
      getPlanLimits(),
    )
    expect(r.overTotal).toBe(false)
    expect([...r.overFileIds]).toEqual([])
  })

  it('accepts an empty staging list', () => {
    const r = checkLimits([], getPlanLimits())
    expect(r.overTotal).toBe(false)
    expect(r.overFileIds.size).toBe(0)
  })
})

describe('limitMessage (copy names the exact limit via formatBytes)', () => {
  it('total violation: template copy with real sizes — "Transfer size X exceeds the Y limit"', () => {
    // 3 GB + 3 GB = 6.00 GB staged vs a 5.00 GB limit (the AC-001 shape).
    const threeGB = 3 * 1024 ** 3
    const files = [{ id: 'a', size: threeGB }, { id: 'b', size: threeGB }]
    const r = checkLimits(files, getPlanLimits())
    expect(limitMessage(files, r, getPlanLimits())).toBe(
      `Transfer size ${formatBytes(threeGB * 2)} exceeds the ${formatBytes(FREE_MAX_TRANSFER)} limit. Remove files to continue.`,
    )
    // Pin the exact copy too — values must render as formatBytes does, not hand-typed.
    expect(limitMessage(files, r, getPlanLimits())).toBe(
      'Transfer size 6.00 GB exceeds the 5.00 GB limit. Remove files to continue.',
    )
  })

  it('single-file violation marks the actionable one and names the per-file limit', () => {
    const files = [{ id: 'big', size: FREE_MAX_FILE + 1 }]
    const r = checkLimits(files, getPlanLimits())
    expect(limitMessage(files, r, getPlanLimits())).toBe(
      `This file exceeds the ${formatBytes(FREE_MAX_FILE)} per-file limit. Remove it to continue.`,
    )
    expect(limitMessage(files, r, getPlanLimits())).toBe(
      'This file exceeds the 5.00 GB per-file limit. Remove it to continue.',
    )
  })

  it('two oversized files use the plural form', () => {
    const files = [{ id: 'a', size: FREE_MAX_FILE + 1 }, { id: 'b', size: FREE_MAX_FILE + 2 }]
    const r = checkLimits(files, getPlanLimits())
    expect(limitMessage(files, r, getPlanLimits())).toBe(
      `2 files exceed the ${formatBytes(FREE_MAX_FILE)} per-file limit. Remove them to continue.`,
    )
  })

  it('returns null when nothing is over', () => {
    const files = [{ id: 'a', size: FREE_MAX_FILE / 4 }]
    const r = checkLimits(files, getPlanLimits())
    expect(limitMessage(files, r, getPlanLimits())).toBeNull()
  })
})

describe('getPersonalMaxEmails', () => {
  it('ignores the workspace overlay', () => {
    setMaxEmails(3)
    setWorkspaceLimits({ limits: getPlanLimits(), maxEmails: 5 })
    expect(getMaxEmails()).toBe(5)
    expect(getPersonalMaxEmails()).toBe(3)
  })
})
