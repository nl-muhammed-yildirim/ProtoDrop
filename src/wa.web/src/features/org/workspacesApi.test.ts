import { afterEach, describe, expect, it, vi } from 'vitest'

import { createWorkspace, fetchWorkspaces } from './workspacesApi'

const body = (over: Record<string, unknown> = {}) => ({
  id: 'w1', name: 'General', description: null, plan: 'free', status: 'active', memberCount: 2, storageBytes: 10, activeTransfers: 1,
  storageAllowedBytes: null, activeTransfersAllowed: null, sentBytes30d: 5, sentCount30d: 1, createdAt: '2026-01-01T00:00:00Z', ...over,
})

let init: RequestInit | undefined
let url = ''
function stub(status: number, json: unknown): void {
  vi.stubGlobal('fetch', async (u: string, i?: RequestInit) => { url = u; init = i; return new Response(JSON.stringify(json), { status }) })
}

afterEach(() => vi.unstubAllGlobals())

describe('fetchWorkspaces (T-043-01-02)', () => {
  it('parses items incl. null allowed values', async () => {
    stub(200, { items: [body(), body({ id: 'w2', storageAllowedBytes: 100, activeTransfersAllowed: 3 })] })
    const out = await fetchWorkspaces('o1')
    expect(out.kind).toBe('list')
    if (out.kind !== 'list') return
    expect(out.items).toHaveLength(2)
    expect(out.items[0].storageAllowedBytes).toBeNull()
    expect(out.items[1].activeTransfersAllowed).toBe(3)
    expect(url).toContain('/orgs/o1/workspaces')
  })

  it('a malformed item is an error', async () => {
    stub(200, { items: [body({ memberCount: 'x' })] })
    expect(await fetchWorkspaces('o1')).toEqual({ kind: 'error' })
  })

  it.each([[401, 'sessionExpired'], [403, 'forbidden'], [404, 'forbidden'], [500, 'error']])('status %i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await fetchWorkspaces('o1')).toEqual({ kind })
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('down') })
    expect(await fetchWorkspaces('o1')).toEqual({ kind: 'error' })
  })
})

describe('createWorkspace (T-043-01-02)', () => {
  it('201 returns the workspace and sends exactly { name }', async () => {
    stub(201, body({ name: 'Design' }))
    const out = await createWorkspace('o1', 'Design')
    expect(out.kind).toBe('created')
    expect(init?.method).toBe('POST')
    expect(init?.body).toBe('{"name":"Design"}')
  })

  it('409 carries the existing name from errors[0].message', async () => {
    stub(409, { code: 'WORKSPACE_NAME_TAKEN', errors: [{ field: 'name', message: 'design' }] })
    expect(await createWorkspace('o1', 'Design')).toEqual({ kind: 'nameTaken', existingName: 'design' })
  })

  it.each([[400, 'invalid'], [401, 'sessionExpired'], [403, 'forbidden'], [500, 'error']])('status %i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await createWorkspace('o1', 'x')).toEqual({ kind })
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('down') })
    expect(await createWorkspace('o1', 'x')).toEqual({ kind: 'error' })
  })
})
