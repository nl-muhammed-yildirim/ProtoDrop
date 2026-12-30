import { afterEach, describe, expect, it } from 'vitest'

import { cachedWorkspaces, forgetWorkspaces, rememberWorkspaces, WORKSPACES_CACHE_MS } from './workspacesCache'

const ITEMS = [{ id: 'w1', name: 'General', plan: 'free', status: 'active', memberCount: 1, storageBytes: 0, activeTransfers: 0, storageAllowedBytes: null, activeTransfersAllowed: null, sentBytes30d: 0, sentCount30d: 0, limitsOverrides: {} }]

afterEach(() => forgetWorkspaces())

describe('workspacesCache (T-043-01-02)', () => {
  it('hits just before the TTL and misses at it', () => {
    rememberWorkspaces('u1', 'o1', ITEMS, () => 1000)
    expect(cachedWorkspaces('u1', 'o1', () => 1000 + WORKSPACES_CACHE_MS - 1)).toBe(ITEMS)
    expect(cachedWorkspaces('u1', 'o1', () => 1000 + WORKSPACES_CACHE_MS)).toBeNull()
  })

  it('misses for another user or org', () => {
    rememberWorkspaces('u1', 'o1', ITEMS, () => 0)
    expect(cachedWorkspaces('u2', 'o1', () => 1)).toBeNull()
    expect(cachedWorkspaces('u1', 'o2', () => 1)).toBeNull()
  })

  it('forget clears the entry', () => {
    rememberWorkspaces('u1', 'o1', ITEMS, () => 0)
    forgetWorkspaces()
    expect(cachedWorkspaces('u1', 'o1', () => 1)).toBeNull()
  })
})
