/**
 * T-060-03-01 (FR-060-3): route -> i18n title key. Mirrors App.tsx's page chain ORDER and session conditions so the
 * tab title names the page that is actually rendered — change both together (routeTitle.test.ts and App.title.test.tsx
 * are the tripwire). No user data can reach a title: keys are a closed union and resolve without interpolation (AC-060-3.3).
 */

import { useDocumentTitle } from './core/i18n/useDocumentTitle'
import { matchAccountPath, matchAccountRoot, matchMagicLinkRedeem } from './features/auth/authRoute'
import { matchProfilePath } from './features/profile/profileRoute'
import { matchPlanPath } from './features/billing/planRoute'
import { matchFilesPath } from './features/files/filesRoute'
import { matchAlbumDetailPath, matchAlbumPath, matchContributePath, matchNewAlbumPath } from './features/albums/albumsRoute'
import { matchDocumentTrackingPath, matchNewDocumentPath, matchSignerPath } from './features/documents/documentsRoute'
import { matchCollectPath, matchCollectionDashboardPath, matchNewCollectionPath } from './features/collections/collectionsRoute'
import { matchResendPath } from './features/sender/resendRoute'
import { matchAdminPath, type AdminScreen } from './features/admin/adminRoute'
import { matchNewOrgPath, matchOrgAuditPath, matchOrgInvitePath, matchOrgMembersPath, matchOrgSecurityPath, matchOrgSettingsPath, matchOrgWorkspacesPath, matchSsoTestPath } from './features/org/orgRoute'
import { matchLinkPath } from './features/recipient/recipientRoute'
import { matchUnsubscribePath } from './features/unsubscribe/unsubscribeRoute'

export const ROUTE_TITLE_KEYS = [
  'app.title.home',
  'app.title.signIn',
  'app.title.profile',
  'app.title.plan',
  'app.title.files',
  'app.title.resend',
  'app.title.adminOverview',
  'app.title.adminTransfers',
  'app.title.adminUsers',
  'app.title.adminFlags',
  'app.title.adminSuppressions',
  'app.title.adminErasures',
  'app.title.newOrg',
  'app.title.org',
  'app.title.orgInvite',
  'app.title.newCollection',
  'app.title.newAlbum',
  'app.title.collection',
  'app.title.collect',
  'app.title.album',
  'app.title.albumDetail',
  'app.title.newDocument',
  'app.title.documentTracking',
  'app.title.sign',
  'app.title.contribute',
  'app.title.recipient',
  'app.title.unsubscribe',
  'app.title.notFound',
  'app.title.error',
] as const

export type RouteTitleKey = (typeof ROUTE_TITLE_KEYS)[number]

const ADMIN_TITLE_KEYS: Record<AdminScreen, RouteTitleKey> = {
  overview: 'app.title.adminOverview',
  transfers: 'app.title.adminTransfers',
  users: 'app.title.adminUsers',
  flags: 'app.title.adminFlags',
  suppressions: 'app.title.adminSuppressions',
  erasures: 'app.title.adminErasures',
}

export function titleKeyForRoute(pathname: string, search: string, signedIn: boolean): RouteTitleKey {
  if (matchUnsubscribePath(pathname) !== null) return 'app.title.unsubscribe'
  if (matchMagicLinkRedeem(pathname, search) !== null) return 'app.title.signIn'
  if (signedIn && (matchProfilePath(pathname) || matchAccountRoot(pathname))) return 'app.title.profile'
  if (signedIn && matchPlanPath(pathname)) return 'app.title.plan'
  if (signedIn && matchFilesPath(pathname)) return 'app.title.files'
  if (signedIn && matchResendPath(pathname) !== null) return 'app.title.resend'
  const adminScreen = matchAdminPath(pathname)
  if (signedIn && adminScreen !== null) return ADMIN_TITLE_KEYS[adminScreen]
  if (matchNewOrgPath(pathname)) return signedIn ? 'app.title.newOrg' : 'app.title.signIn'
  if (matchOrgSettingsPath(pathname) !== null) return signedIn ? 'app.title.org' : 'app.title.signIn'
  if (matchOrgMembersPath(pathname) !== null) return signedIn ? 'app.title.org' : 'app.title.signIn'
  if (matchOrgAuditPath(pathname) !== null) return signedIn ? 'app.title.org' : 'app.title.signIn'
  if (matchOrgWorkspacesPath(pathname) !== null) return signedIn ? 'app.title.org' : 'app.title.signIn'
  if (matchOrgSecurityPath(pathname) !== null) return signedIn ? 'app.title.org' : 'app.title.signIn'
  if (matchSsoTestPath(pathname)) return 'app.title.org' // T-038-01: the test sign-in result popup needs no session
  if (matchOrgInvitePath(pathname)) return 'app.title.orgInvite'
  if (matchNewCollectionPath(pathname)) return signedIn ? 'app.title.newCollection' : 'app.title.signIn'
  if (matchNewAlbumPath(pathname)) return signedIn ? 'app.title.newAlbum' : 'app.title.signIn'
  if (matchAlbumDetailPath(pathname) !== null) return signedIn ? 'app.title.albumDetail' : 'app.title.signIn'
  if (matchNewDocumentPath(pathname)) return signedIn ? 'app.title.newDocument' : 'app.title.signIn'
  if (matchSignerPath(pathname) !== null) return 'app.title.sign'
  if (matchDocumentTrackingPath(pathname) !== null) return signedIn ? 'app.title.documentTracking' : 'app.title.signIn'
  if (matchCollectionDashboardPath(pathname) !== null) return signedIn ? 'app.title.collection' : 'app.title.signIn'
  if (matchAccountPath(pathname)) return 'app.title.signIn'
  if (matchCollectPath(pathname) !== null) return 'app.title.collect'
  if (matchContributePath(pathname) !== null) return 'app.title.contribute'
  if (matchAlbumPath(pathname) !== null) return 'app.title.album'
  if (matchLinkPath(pathname) !== null) return 'app.title.recipient'
  if (pathname === '/') return 'app.title.home'
  return 'app.title.notFound'
}

export function useRouteTitle(pathname: string, search: string, signedIn: boolean): void {
  useDocumentTitle(titleKeyForRoute(pathname, search, signedIn))
}

export function RouteTitle(props: { pathname: string; search: string; signedIn: boolean }): null {
  useRouteTitle(props.pathname, props.search, props.signedIn)
  return null
}
