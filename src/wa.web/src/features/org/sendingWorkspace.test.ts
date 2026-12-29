import { afterEach, describe, expect, it, vi } from 'vitest'

import i18n from '../../core/i18n/init'
import { loadSendingWorkspace, readSendingWorkspace } from './sendingWorkspace'

const LIMITS = { maxTransferSize: 100, maxSingleFile: 50, retentionDays: 30, maxEmails: 100, storageQuota: 1000, activeTransfersMax: null }
const MEMBER = { userId: 'u1', workspace: { id: 'w1', name: 'General', planCode: 'business', limits: LIMITS } }

afterEach(() => vi.unstubAllGlobals())

describe('readSendingWorkspace (T-040-04-02)', () => {
  it('member body -> full object', () => {
    expect(readSendingWorkspace(MEMBER, 'u1')).toEqual({ id: 'w1', name: 'General', plan: { planCode: 'business', ...LIMITS } })
  })
  it('other user -> null', () => expect(readSendingWorkspace(MEMBER, 'u2')).toBeNull())
  it('no workspace key -> null', () => expect(readSendingWorkspace({ userId: 'u1' }, 'u1')).toBeNull())
  it('key without plan fields (older server) -> plan null', () => {
    expect(readSendingWorkspace({ userId: 'u1', workspace: { id: 'w1', name: 'General' } }, 'u1')).toEqual({ id: 'w1', name: 'General', plan: null })
  })
  it('junk bodies -> null', () => {
    expect(readSendingWorkspace(null, 'u1')).toBeNull()
    expect(readSendingWorkspace({ userId: 'u1', workspace: { id: 'w1', name: '' } }, 'u1')).toBeNull()
  })
})

describe('loadSendingWorkspace (T-040-04-02)', () => {
  it('401 -> null', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('{}', { status: 401 })))
    expect(await loadSendingWorkspace('u1')).toBeNull()
  })
  it('fetch throws -> null', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => { throw new Error('offline') }))
    expect(await loadSendingWorkspace('u1')).toBeNull()
  })
  it('found -> strings registered', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(MEMBER), { status: 200 })))
    const ws = await loadSendingWorkspace('u1')
    expect(ws?.name).toBe('General')
    expect(i18n.getFixedT('en')('org.sending.personal')).toBe('Personal send instead')
  })
})
