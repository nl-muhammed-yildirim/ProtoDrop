import { useCallback, useEffect, useState } from 'react'

import { API_BASE } from './core/config/apiBase'
import TopBar from './core/TopBar'
import type { StoredProfile } from './core/auth/session'
import { clearSession, readSession, writeSession } from './core/auth/session'
// T-015-02 (FR-015-4 / AC-015-3): live OS theme tracking — listener registered only while in system mode.
import { useSystemTheme } from './core/theme/useSystemTheme'
import { resolveTheme } from './core/theme/resolveTheme'
import { useUploadEngine } from './core/upload/UploadEngine'
import PlanLimitsSync from './core/upload/PlanLimitsSync'
import { getGuestLimits, getPlanLimits } from './core/upload/planLimits'
import { getTraceParent } from './core/traceparent'
import i18n from './core/i18n/init'
import DropZone from './features/landing/DropZone'
import StagingList from './features/landing/StagingList'
import LifecycleSection from './features/landing/LifecycleSection'
import RecipientPreviewSection from './features/landing/RecipientPreviewSection'
import CollectSection from './features/landing/CollectSection'
import PlansSection from './features/landing/PlansSection'
import FaqSection from './features/landing/FaqSection'
import SiteFooter from './features/landing/SiteFooter'
import { FeatureGate } from './core/features/FeatureGate'
import { useFeatureGate } from './core/features/featureGates'
import { useFinalize } from './features/landing/finalizeState'
import AuthPage from './features/auth/AuthPage'
import MagicLinkRedeemPage from './features/auth/MagicLinkRedeemPage'
import { matchAccountPath, matchAccountRoot, matchMagicLinkRedeem } from './features/auth/authRoute'
import ProfilePage from './features/profile/ProfilePage'
import { matchProfilePath, PROFILE_PATH } from './features/profile/profileRoute'
import PlanPage from './features/billing/PlanPage'
import { matchPlanPath } from './features/billing/planRoute'
import FilesPage from './features/files/FilesPage'
import { matchFilesPath } from './features/files/filesRoute'
import CreateCollectionPage from './features/collections/CreateCollectionPage'
import CollectPage from './features/collections/CollectPage'
import CollectionDashboardPage from './features/collections/CollectionDashboardPage'
import { isResubmit, matchCollectPath, matchCollectionDashboardPath, matchNewCollectionPath } from './features/collections/collectionsRoute'
import RecipientPage from './features/recipient/RecipientPage'
import UnsubscribePage from './features/unsubscribe/UnsubscribePage'
import ReSendScreen from './features/sender/ReSendScreen'
import { matchResendPath } from './features/sender/resendRoute'
import AdminShell from './features/admin/AdminShell'
import { matchAdminPath } from './features/admin/adminRoute'
import { matchLinkPath } from './features/recipient/recipientRoute'
import { matchUnsubscribePath } from './features/unsubscribe/unsubscribeRoute'
import { RouteTitle } from './routeTitle'
import AppErrorBoundary from './features/errors/AppErrorBoundary'
import ErrorScreen from './features/errors/ErrorScreen'

/**
 * T-003-02 (FR-003-1): pathname routing — /t/{linkId} → recipient page; landing unchanged at /.
 * T-008-03: TopBar above <main> on every route (guest "Sign in" / signed-in avatar); /account/* → AuthPage.
 * Read-once + popstate refresh: the app has no router yet, so this is the minimal change that keeps
 * pushState (tests) and browser back/forward both working. The typeof guard keeps the SSR test
 * (App.test.tsx) hermetic — it renders App in node where window does not exist.
 */
export default function App() {
  const [pathname, setPathname] = useState(() => (typeof window === 'undefined' ? '/' : window.location.pathname))
  // CHORE-magic-link-redeem: query string for the emailed /auth?ml= link; same SSR-safe init + popstate refresh as pathname.
  const [search, setSearch] = useState(() => (typeof window === 'undefined' ? '' : window.location.search))
  // T-008-03: lazy-init from localStorage; the typeof-window guard inside readSession keeps SSR null.
  const [session, setSession] = useState<StoredProfile | null>(() => readSession())

  // T-015-02 (FR-015-4 / AC-015-3): live OS tracking — guests are system by default (FR-015-1); the hook
  // registers its matchMedia listener only while in system mode, so explicit light/dark never follow the OS.
  useSystemTheme(session?.theme ?? 'system')

  // Bumped when the signed-in user's plan limits load, so StagingList (reads getPlanLimits() on render) re-renders.
  const [, setLimitsVersion] = useState(0)

  useEffect(() => {
    const onPop = () => {
      setPathname(window.location.pathname)
      setSearch(window.location.search)
    }
    window.addEventListener('popstate', onPop)
    return () => window.removeEventListener('popstate', onPop)
  }, [])

  // T-014-05 (AC-014-3): components read i18n.t during render — re-render the tree when the language switches.
  const [, setLanguage] = useState(() => i18n.language)
  useEffect(() => {
    const onChange = (lng: string) => setLanguage(lng)
    i18n.on('languageChanged', onChange)
    return () => i18n.off('languageChanged', onChange)
  }, [])

  const linkId = matchLinkPath(pathname)
  const collectLinkId = matchCollectPath(pathname)
  const dashboardCollectionId = matchCollectionDashboardPath(pathname) // US-027-01
  const unsubscribeToken = matchUnsubscribePath(pathname)
  const magicLinkToken = matchMagicLinkRedeem(pathname, search)
  // T-010-03 (FR-010-4): re-send route — /resend/{originalTransferId}; requires a signed-in user (T-010-01 owner scope).
  const resendTransferId = matchResendPath(pathname)
  // T-011-10 (FR-011-2): admin console — /admin/{screen}; role gating happens inside AdminShell via /auth/me.
  const adminScreen = matchAdminPath(pathname)
  // T-060-04-01 (FR-060-4): a signed-in visitor on the account root is sent on to the profile.
  const redirectAccountRoot = session !== null && matchAccountRoot(pathname)
  // T-060-04-01 (AC-060-4.1, EC-060-4.2): signed-in /account → /account/profile in place (replaceState: no extra
  // history entry, so Back never bounces). The render chain already shows ProfilePage for this case — nothing flashes.
  useEffect(() => {
    if (!redirectAccountRoot || !matchAccountRoot(window.location.pathname)) return
    // D-8: any ?query/#hash on /account is dropped on purpose — nothing on /account or the profile reads them.
    window.history.replaceState(window.history.state, '', PROFILE_PATH)
    setPathname(window.location.pathname)
    setSearch(window.location.search)
  }, [redirectAccountRoot])
  const hasFiles = useUploadEngine((s) => s.files.length > 0)
  // T-001-10 handoff: once finalize mints the linkId, hide the DropZone so LinkScreen is the only surface (no upload area above it).
  const finalized = useFinalize((s) => s.finalized)
  // US-062-04 (AC-062-4.2): store read only (the section's FeatureGate kicks the fetch); the header link follows the section.
  const collectOn = useFeatureGate('feature.collect')
  const landingBands = pathname === '/' && !hasFiles && finalized === null

  // T-008-09 (D-5): post-delete toast — App state survives the ProfilePage unmount on redirect; DropZone renders it.
  const [deleteToast, setDeleteToast] = useState<string | null>(null)

  useEffect(() => {
    if (!deleteToast) return
    const t = window.setTimeout(() => setDeleteToast(null), 5000)   // DropZone toast precedent: 5 s auto-dismiss
    return () => window.clearTimeout(t)
  }, [deleteToast])

  const goHome = () => {
    window.history.pushState('', '', '/')
    window.dispatchEvent(new PopStateEvent('popstate')) // existing popstate listener updates pathname.
  }

  // T-060-01-01: top-bar link navigation (same pushState + popstate shape as goHome; goHome stays untouched for its useCallback users).
  const navigate = (path: string) => {
    window.history.pushState('', '', path)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }

  // One sign-in callback for password login (AuthPage) and the emailed-link redeem page; stable identity so the redeem effect never re-runs.
  // goHome only touches window + popstate (no state), so the empty dep list is correct.
  // US-062-04 (AC-062-4.3): a guest who signed in from the Collect CTA stays on /collections/new, where
  // CreateCollectionPage shows the form or the plan requirement; every other path goes home.
  // US-062-03 (AC-062-3.2): a guest who chose a plan on the landing stays on /account/plan after signing in.
  const handleSignedIn = useCallback((p: StoredProfile) => {
    setSession(p)
    if (!matchNewCollectionPath(window.location.pathname) && !matchPlanPath(window.location.pathname)) goHome()
  }, [])

  // Emailed-link redeem: MagicLinkRedeemPage has already REPLACED the /auth?ml=<token> entry with '/' (no push, so Back
  // never re-lands on the consumed link); only the session + the popstate refresh are left to do here.
  const handleRedeemed = useCallback((p: StoredProfile) => {
    setSession(p)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }, [])

  const handleSignOut = () => {
    // T-008-07: POST /auth/logout clears the server-side wa.session cookie (T-008-06, TA-4.2#13).
    // Fire-and-forget with a local fallback — even if the network fails we still clear the client session
    // so the TopBar returns to "Sign in" (exit check c); the stale server-side cookie will 401 on next GET /auth/me.
    fetch(`${API_BASE}/auth/logout`, { method: 'POST', credentials: 'include', headers: { traceparent: getTraceParent() } }).catch(() => {})
    clearSession()
    setSession(null)
    goHome()
  }

  // T-060-04-01 (D-7): the server said the session is gone (admin 401/404) — drop the local copy only (no POST /auth/logout),
  // so the following navigate('/account') shows the sign-in form instead of redirecting to a profile built from stale data.
  const handleSessionExpired = () => {
    clearSession()
    setSession(null)
  }

  const handleDeleteAccount = () => {
    // T-008-09 (FR-008-8): DELETE already returned 2xx — account is gone server-side, cookie cleared by the API.
    // Order matters (unlike sign-out's fire-and-forget D-3 of T-008-07): the toast claims success, so it only
    // fires on a confirmed 2xx; local state then clears unconditionally — a failed server outcome is impossible here.
    clearSession()
    setSession(null)
    setDeleteToast(i18n.t('app.toast.accountDeleted'))
    goHome()   // pushState / + popstate dispatch (existing App helper) → ProfilePage unmounts, landing renders.
  }

  const handleThemeChange = (theme: 'system' | 'light' | 'dark') => {
    // Single source of truth for theme across TopBar + ProfilePage. The PATCH itself is owned by the
    // component that initiated it (ProfilePage.changeTheme or — in this task's scope — nothing else,
    // because TopBar's theme buttons are wired to the same onThemeChange but its own PATCH lives in D-4).
    setSession((s) => (s ? { ...s, theme } : s))
    if (!session) return   // guests have no mirror to update — nothing else for them here.
    // T-015-02 (D-1): TopBar's theme buttons fire only onThemeChange — App owns the resolved attribute switch + persistence so both surfaces work in place.
    document.documentElement.setAttribute('data-theme', resolveTheme(theme, window.matchMedia('(prefers-color-scheme: dark)').matches))   // jsdom tests install a stub (matchMediaStub.ts)
    writeSession({ ...session, theme })   // T-015-02 (AC-015-1): keep the bootstrap's localStorage mirror fresh for TopBar-initiated changes.
  }

  return (
    <AppErrorBoundary>
      <>
        <RouteTitle pathname={pathname} search={search} signedIn={session !== null} />
        <TopBar
          profile={session}
          pathname={pathname}
          onNavigate={navigate}
          onNavigateAccount={() => {
            window.history.pushState('', '', session ? PROFILE_PATH : '/account')
            window.dispatchEvent(new PopStateEvent('popstate'))
          }}
          onThemeChange={handleThemeChange}
          onSignOut={handleSignOut}
          collectLink={collectOn && landingBands}
        />
        <main>
          {unsubscribeToken !== null ? (
            <UnsubscribePage token={unsubscribeToken} />
          ) : magicLinkToken !== null ? (
            // CHORE-magic-link-redeem (FR-008-1, EC-008-3): emailed /auth?ml= link — redeems regardless of current session.
            <MagicLinkRedeemPage token={magicLinkToken} onSignedIn={handleRedeemed} />
          ) : session && (matchProfilePath(pathname) || matchAccountRoot(pathname)) ? (
            // T-060-04-01: the account root renders the profile at once; the effect above syncs the URL.
            <ProfilePage profile={session} onSignedIn={setSession} onThemeChange={handleThemeChange} onDeleteAccount={handleDeleteAccount} />
          ) : session && matchPlanPath(pathname) ? (
            <PlanPage />
          ) : session && matchFilesPath(pathname) ? (
            <FilesPage onNewTransfer={goHome} />
          ) : session && resendTransferId !== null ? (
            // T-010-03 (FR-010-4): re-send screen — the ORIGINAL transfer's ID from My Files rows; endpoint 16 mints a new draft.
            <ReSendScreen originalTransferId={resendTransferId} onUpload={goHome} />
          ) : session && adminScreen !== null ? (
            // T-011-10 (FR-011-2): admin console — gated on session like files/profile; role gating inside AdminShell via /auth/me.
            <AdminShell screen={adminScreen} onSessionExpired={handleSessionExpired} />
          ) : matchNewCollectionPath(pathname) ? (
            // US-025-01 (F-COL-001): create-collection screen; a signed-out visitor gets the sign-in card.
            session ? <CreateCollectionPage /> : <AuthPage onSignedIn={handleSignedIn} />
          ) : dashboardCollectionId !== null ? (
            // US-027-01 (F-COL-003): the owner's submissions dashboard; a signed-out visitor gets the sign-in card.
            session ? <CollectionDashboardPage collectionId={dashboardCollectionId} /> : <AuthPage onSignedIn={handleSignedIn} />
          ) : matchAccountPath(pathname) ? (
            // Signed-out guest keeps the sign-in card; /account/profile with no session falls
            // through here too (it still matches ACCOUNT_PATH_RE — order above is what wins).
            // A signed-in /account no longer reaches this branch (T-060-04-01).
            <AuthPage onSignedIn={handleSignedIn} />
          ) : collectLinkId !== null ? (
            // US-025-02 (AC-025-2): guest collection page — no session needed.
            <CollectPage linkId={collectLinkId} resubmit={isResubmit(search)} />
          ) : linkId !== null ? (
            <RecipientPage linkId={linkId} />
          ) : pathname === '/' ? (
            <>
              {/* T-001-10 handoff: once the link is minted, hide the drop zone — LinkScreen (inside StagingList) becomes the only surface. */}
              {/* Signed-in users pre-check uploads against their own plan; guests keep the Free defaults. Landing-only so other routes make no extra request. */}
              <PlanLimitsSync signedIn={session !== null} onLoaded={() => setLimitsVersion((v) => v + 1)} />
              {finalized === null && <DropZone toast={deleteToast} limits={getPlanLimits()} />}
              {hasFiles && <StagingList guest={session === null} />}
              {/* US-062-02 (EC-062-2.1): explanatory bands only on the empty landing; they unmount once a file is staged. */}
              {!hasFiles && finalized === null && (
                <>
                  <LifecycleSection limits={getGuestLimits()} />
                  <RecipientPreviewSection limits={getGuestLimits()} />
                  {/* US-062-04 (AC-062-4.1/4.2): absent, not disabled, while feature.collect is off. */}
                  <FeatureGate gate="feature.collect"><CollectSection onNavigate={navigate} /></FeatureGate>
                  {/* US-062-03 (AC-062-3.1): plan table from GET /plans; absent while the catalogue is unavailable. */}
                  <PlansSection onNavigate={navigate} />
                  {/* US-062-05 (AC-062-5.1): FAQ is the last band. */}
                  <FaqSection />
                </>
              )}
            </>
          ) : (
            // T-013-02 (FR-013-5): SPA 404 — any unmatched path renders the §4.6 error layout with Go to home.
            // No Ref line: no API request happened for an unknown SPA route.
            <ErrorScreen
              titleKey="notFoundTitle"
              actionLabelKey="goHome"
              onAction={goHome}
            />
          )}
          {/* US-062-05 (AC-062-5.1/5.2): guest footer at the end of the scrolling content (not pinned); signed-in users set language in Profile. */}
          {session === null && <SiteFooter />}
        </main>
      </>
    </AppErrorBoundary>
  )
}
