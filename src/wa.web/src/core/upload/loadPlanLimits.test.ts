import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { loadPlanLimits } from './loadPlanLimits'
import { checkLimits, getMaxEmails, getPlanLimits, resetPlanLimits } from './planLimits'

const SIX_GIB = 6 * 1024 ** 3
const PRO = 21474836480
const FREE = 5368709120
const FREE_RETENTION = 7
const PRO_RETENTION = 30

beforeEach(() => resetPlanLimits())
afterEach(() => {
  resetPlanLimits()
  vi.unstubAllGlobals()
})

describe('loadPlanLimits', () => {
  it('success: applies the plan limits, so a 6 GiB file is within Pro but flagged on Free', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => ({ planCode: 'pro', limits: { maxTransferSize: PRO, maxSingleFile: PRO, retentionDays: PRO_RETENTION } }) })
    vi.stubGlobal('fetch', fetchMock)

    expect(checkLimits([{ id: 'a', size: SIX_GIB }], getPlanLimits()).overFileIds.has('a')).toBe(true) // Free default
    expect(await loadPlanLimits()).toBe(true)

    expect(fetchMock.mock.calls[0][0]).toBe('http://localhost:8080/api/v1/billing/plan')
    expect(fetchMock.mock.calls[0][1].credentials).toBe('include')
    expect(getPlanLimits()).toEqual({ maxTransferSize: PRO, maxSingleFile: PRO, retentionDays: PRO_RETENTION })
    const r = checkLimits([{ id: 'a', size: SIX_GIB }], getPlanLimits())
    expect(r.overTotal).toBe(false)
    expect(r.overFileIds.size).toBe(0)
  })

  it('limits without retentionDays keep the default retention but apply the byte caps', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ planCode: 'pro', limits: { maxTransferSize: PRO, maxSingleFile: PRO } }) }))
    expect(await loadPlanLimits()).toBe(true)
    expect(getPlanLimits()).toEqual({ maxTransferSize: PRO, maxSingleFile: PRO, retentionDays: FREE_RETENTION })
  })

  it('applies limits.maxEmails when it is a positive integer (AC-064-2.3)', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ limits: { maxTransferSize: PRO, maxSingleFile: PRO, maxEmails: 100 } }) }))
    expect(await loadPlanLimits()).toBe(true)
    expect(getMaxEmails()).toBe(100)
  })

  it.each([undefined, 0, -5, 2.5, 'x'])('ignores maxEmails %s and keeps the Free cap', async (bad) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ limits: { maxTransferSize: PRO, maxSingleFile: PRO, maxEmails: bad } }) }))
    expect(await loadPlanLimits()).toBe(true)
    expect(getMaxEmails()).toBe(20)
  })

  it('non-ok response keeps the Free defaults', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, json: async () => ({}) }))
    expect(await loadPlanLimits()).toBe(false)
    expect(getPlanLimits()).toEqual({ maxTransferSize: FREE, maxSingleFile: FREE, retentionDays: FREE_RETENTION })
  })

  it('network failure keeps the Free defaults', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('offline')))
    expect(await loadPlanLimits()).toBe(false)
    expect(getPlanLimits()).toEqual({ maxTransferSize: FREE, maxSingleFile: FREE, retentionDays: FREE_RETENTION })
  })

  it('response without limits keeps the Free defaults', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ planCode: 'pro' }) }))
    expect(await loadPlanLimits()).toBe(false)
    expect(getPlanLimits()).toEqual({ maxTransferSize: FREE, maxSingleFile: FREE, retentionDays: FREE_RETENTION })
  })
})
