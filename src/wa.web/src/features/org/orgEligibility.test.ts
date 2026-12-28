import { describe, expect, it } from 'vitest'

import { readOrgEligibility } from './orgEligibility'

describe('readOrgEligibility (T-040-01-02)', () => {
  it.each([
    ['business, no workspace', { userId: 'u1', planCode: 'business' }, 'create'],
    ['business with workspace', { userId: 'u1', planCode: 'business', workspace: { id: 'w', name: 'W' } }, 'member'],
    ['pro', { userId: 'u1', planCode: 'pro' }, 'notBusiness'],
    ['free', { userId: 'u1', planCode: 'free' }, 'notBusiness'],
    ['no plan', { userId: 'u1' }, 'unknown'],
    ['plan not a string', { userId: 'u1', planCode: 5 }, 'unknown'],
    ['other user', { userId: 'u2', planCode: 'business' }, 'unknown'],
    ['no user', { planCode: 'business' }, 'unknown'],
    ['workspace null', { userId: 'u1', planCode: 'business', workspace: null }, 'create'],
    ['null body', null, 'unknown'],
    ['string body', 'x', 'unknown'],
  ])('%s -> %s', (_n, body, expected) => {
    expect(readOrgEligibility(body, 'u1')).toBe(expected)
  })
})
