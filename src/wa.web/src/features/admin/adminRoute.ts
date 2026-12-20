/**
 * T-011-10 (UI-Reference §5.6): pure /admin/* path matcher — App reads
 * window.location.pathname and passes the matched sub-screen by prop, so AdminShell stays free of
 * any window dependency (same convention as filesRoute.ts). Exact match only: '/admin' alone → null;
 * the six admin screens own their exact paths. No window access — App.test.tsx must stay hermetic.
 */

export const ADMIN_OVERVIEW_PATH = '/admin/overview'
export const ADMIN_TRANSFERS_PATH = '/admin/transfers'
export const ADMIN_USERS_PATH = '/admin/users'
export const ADMIN_FLAGS_PATH = '/admin/flags'
export const ADMIN_SUPPRESSIONS_PATH = '/admin/suppressions'
export const ADMIN_ERASURES_PATH = '/admin/erasures'

export type AdminScreen = 'overview' | 'transfers' | 'users' | 'flags' | 'suppressions' | 'erasures'

// §5.6 order — left nav renders these in this exact sequence. labelKey → i18n (TA-8.5).
export const ADMIN_NAV_ITEMS: { screen: AdminScreen; path: string; labelKey: string }[] = [
  { screen: 'overview', path: ADMIN_OVERVIEW_PATH, labelKey: 'admin.nav.overview' },
  { screen: 'transfers', path: ADMIN_TRANSFERS_PATH, labelKey: 'admin.nav.transfers' },
  { screen: 'users', path: ADMIN_USERS_PATH, labelKey: 'admin.nav.users' },
  { screen: 'flags', path: ADMIN_FLAGS_PATH, labelKey: 'admin.nav.flags' },
  { screen: 'suppressions', path: ADMIN_SUPPRESSIONS_PATH, labelKey: 'admin.nav.suppressions' },
  { screen: 'erasures', path: ADMIN_ERASURES_PATH, labelKey: 'admin.nav.erasures' },
]

export function matchAdminPath(pathname: string): AdminScreen | null {
  switch (pathname) {
    case ADMIN_OVERVIEW_PATH: return 'overview'
    case ADMIN_TRANSFERS_PATH: return 'transfers'
    case ADMIN_USERS_PATH: return 'users'
    case ADMIN_FLAGS_PATH: return 'flags'
    case ADMIN_SUPPRESSIONS_PATH: return 'suppressions'
    case ADMIN_ERASURES_PATH: return 'erasures'
    default: return null
  }
}
