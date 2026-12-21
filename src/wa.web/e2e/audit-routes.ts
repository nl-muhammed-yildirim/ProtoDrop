import type { AuditRoute } from './a11y-helpers'
import { UNKNOWN_LINK_ID } from './sql'

/**
 * The 22 audited routes shared by a11y-audit.spec.ts (T-070-01-01) and locale-length.spec.ts (T-070-02-01). Kept out of the
 * specs because a Playwright spec must not import another spec (its tests would be registered twice). The seeded link ids
 * are read lazily, after the spec's beforeAll has filled `links`.
 */

/** Seeded link ids the recipient routes need; filled by the spec's beforeAll. */
export interface AuditLinks { recipient: string; gate: string }

export const ADMIN_PATHS = ['overview', 'transfers', 'users', 'flags', 'suppressions', 'erasures']
const ZERO_UUID = '00000000-0000-0000-0000-000000000000'

/** Builds the route list; paths are closures so they read `links` at test time. */
export function auditRoutes(links: AuditLinks): AuditRoute[] {
  return [
    { id: 'landing', access: 'guest', path: () => '/', state: 'empty' },
    {
      id: 'landing-staged',
      access: 'guest',
      path: () => '/',
      state: 'staging list',
      setup: async (page) => {
        await page.locator('.dz input[type=file]').setInputFiles({ name: 'a11y-audit.txt', mimeType: 'text/plain', buffer: Buffer.from('a11y') })
        await page.waitForLoadState('networkidle')
      },
    },
    { id: 'sign-in', access: 'guest', path: () => '/account', state: 'form' },
    { id: 'recipient', access: 'guest', path: () => `/t/${links.recipient}`, state: 'active, 1 file' },
    { id: 'recipient-gate', access: 'guest', path: () => `/t/${links.gate}`, state: 'password gate' },
    { id: 'recipient-missing', access: 'guest', path: () => `/t/${UNKNOWN_LINK_ID}`, state: 'not found' },
    { id: 'collect-missing', access: 'guest', path: () => `/collect/${UNKNOWN_LINK_ID}`, state: 'not found' },
    { id: 'unsubscribe', access: 'guest', path: () => '/unsubscribe/a11y-audit-token', state: 'invalid token' },
    { id: 'magic-link', access: 'guest', path: () => '/auth?ml=invalid', state: 'invalid or expired token' },
    { id: 'not-found', access: 'guest', path: () => '/a11y-audit-missing', state: 'SPA 404' },
    { id: 'profile', access: 'user', path: () => '/account/profile', state: 'own profile' },
    { id: 'plan', access: 'user', path: () => '/account/plan', state: 'Free plan' },
    { id: 'files', access: 'user', path: () => '/files', state: 'empty list' },
    { id: 'new-collection', access: 'user', path: () => '/collections/new', state: 'Free (plan requirement)' },
    { id: 'collection-missing', access: 'user', path: () => `/collections/${'0'.repeat(32)}`, state: 'not found' },
    { id: 'resend-missing', access: 'user', path: () => `/resend/${ZERO_UUID}`, state: 'not found' },
    ...ADMIN_PATHS.map((p): AuditRoute => ({ id: `admin-${p}`, access: 'admin-stub', path: () => `/admin/${p}`, state: 'shell + empty or error state' })),
  ]
}
