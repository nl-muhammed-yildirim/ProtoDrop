import { afterEach, describe, expect, it, vi } from 'vitest'

import { archiveWorkspace, createWorkspace, fetchWorkspaces, moveMemberToWorkspace, updateWorkspace } from './workspacesApi'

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

describe('limitsOverrides on rows (T-043-02-04)', () => {
  it('parses present keys; absent is {}', async () => {
    stub(200, { items: [body({ limitsOverrides: { storageQuota: 0, retentionDays: 3 } }), body({ id: 'w2' })] })
    const out = await fetchWorkspaces('o1')
    if (out.kind !== 'list') throw new Error('expected list')
    expect(out.items[0].limitsOverrides).toEqual({ storageQuota: 0, retentionDays: 3 })
    expect(out.items[1].limitsOverrides).toEqual({})
  })

  it.each([[{ diskSpace: 1 }], [{ storageQuota: '1' }], [[1]], [null]])('malformed %j is an error', async (bad) => {
    stub(200, { items: [body({ limitsOverrides: bad })] })
    expect(await fetchWorkspaces('o1')).toEqual({ kind: 'error' })
  })
})

describe('updateWorkspace (T-043-02-04)', () => {
  it('PATCHes the workspace url with the exact body', async () => {
    stub(200, {})
    const out = await updateWorkspace('o1', 'w 2', { plan: 'business', limitsOverrides: { storageQuota: 5 } })
    expect(out).toEqual({ kind: 'saved' })
    expect(init?.method).toBe('PATCH')
    expect(url).toContain('/orgs/o1/workspaces/w%202')
    expect(init?.body).toBe('{"plan":"business","limitsOverrides":{"storageQuota":5}}')
  })

  it.each([[400, 'invalid'], [401, 'sessionExpired'], [403, 'forbidden'], [404, 'forbidden'], [409, 'error'], [500, 'error']])('status %i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await updateWorkspace('o1', 'w1', { plan: 'free', limitsOverrides: {} })).toEqual({ kind })
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('down') })
    expect(await updateWorkspace('o1', 'w1', { plan: 'free', limitsOverrides: {} })).toEqual({ kind: 'error' })
  })
})

describe('archiveWorkspace (T-043-02-04)', () => {
  it('POSTs /archive without a body', async () => {
    stub(200, {})
    expect(await archiveWorkspace('o1', 'w2')).toEqual({ kind: 'archived' })
    expect(init?.method).toBe('POST')
    expect(init?.body).toBeUndefined()
    expect(url).toContain('/orgs/o1/workspaces/w2/archive')
  })

  it.each([[400, 'invalid'], [401, 'sessionExpired'], [404, 'forbidden'], [500, 'error']])('status %i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await archiveWorkspace('o1', 'w2')).toEqual({ kind })
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('down') })
    expect(await archiveWorkspace('o1', 'w2')).toEqual({ kind: 'error' })
  })
})

describe('moveMemberToWorkspace (T-043-01-03)', () => {
  it('PATCHes the member route without a body and reads the answer', async () => {
    stub(200, { userId: 'u2', workspaceId: 'w2', workspaceName: 'Marketing' })
    expect(await moveMemberToWorkspace('o1', 'w2', 'u2')).toEqual({ kind: 'moved', workspaceId: 'w2', workspaceName: 'Marketing' })
    expect(init?.method).toBe('PATCH')
    expect(init?.credentials).toBe('include')
    expect(init?.body).toBeUndefined()
    expect((init?.headers as Record<string, string>).traceparent).toBeTruthy()
    expect(url.endsWith('/orgs/o1/workspaces/w2/members/u2')).toBe(true)
  })

  it('a 200 without the fields is an error', async () => {
    stub(200, {})
    expect(await moveMemberToWorkspace('o1', 'w2', 'u2')).toEqual({ kind: 'error' })
  })

  it.each([[400, 'archived'], [404, 'notFound'], [401, 'sessionExpired'], [403, 'forbidden'], [500, 'error']])('status %i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await moveMemberToWorkspace('o1', 'w2', 'u2')).toEqual({ kind })
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('down') })
    expect(await moveMemberToWorkspace('o1', 'w2', 'u2')).toEqual({ kind: 'error' })
  })
})
