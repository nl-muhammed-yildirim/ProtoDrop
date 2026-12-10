import { afterEach, describe, expect, it, vi } from 'vitest'
import { loadStorageUsage, parseStorageUsage } from './storageUsage'

function stub(res: (args?: unknown) => Promise<unknown>) {
  const f = vi.fn((...args: [string, RequestInit?]) => res(args))
  vi.stubGlobal('fetch', f)
  return f
}
const ok = (body: unknown) => () => Promise.resolve({ ok: true, json: () => Promise.resolve(body) })

afterEach(() => vi.unstubAllGlobals())

describe('parseStorageUsage (T-065-04-01)', () => {
  it('Valid_ReturnsObject', () => {
    expect(parseStorageUsage({ storage: { usedBytes: 1, allowedBytes: 5 } })).toEqual({ usedBytes: 1, allowedBytes: 5 })
  })
  it.each([
    ['missing storage', {}],
    ['string bytes', { storage: { usedBytes: '1', allowedBytes: 5 } }],
    ['negative', { storage: { usedBytes: -1, allowedBytes: 5 } }],
    ['NaN', { storage: { usedBytes: Number.NaN, allowedBytes: 5 } }],
    ['null body', null],
  ])('%s -> null', (_n, dto) => {
    expect(parseStorageUsage(dto)).toBeNull()
  })
})

describe('loadStorageUsage (T-065-04-01)', () => {
  it('Ok_ReturnsValueFromPlanUrl', async () => {
    const f = stub(ok({ storage: { usedBytes: 2, allowedBytes: 9 } }))
    expect(await loadStorageUsage()).toEqual({ usedBytes: 2, allowedBytes: 9 })
    expect(f.mock.calls[0][0]).toBe('http://localhost:8080/api/v1/billing/plan')
  })
  it('ServerError_Null', async () => {
    stub(() => Promise.resolve({ ok: false, json: () => Promise.resolve({}) }))
    expect(await loadStorageUsage()).toBeNull()
  })
  it('FetchRejects_Null', async () => {
    stub(() => Promise.reject(new TypeError('offline')))
    expect(await loadStorageUsage()).toBeNull()
  })
  it('TransferListBody_Null', async () => {
    stub(ok({ items: [], nextCursor: null }))
    expect(await loadStorageUsage()).toBeNull()
  })
})
