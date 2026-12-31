import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react'

import { API_BASE } from './core/config/apiBase'
import TopBar from './core/TopBar'
import type { StoredProfile } from './core/auth/session'
import { clearSession, readSession, writeSession } from './core/auth/session'
// T-015-02 (FR-015-4 / AC-015-3): live OS theme tracking — listener registered only while in system mode.
import { useSystemTheme } from './core/theme/useSystemTheme'
import { resolveTheme } from './core/theme/resolveTheme'
import { ConfirmDialog } from './core/ui/ConfirmDialog'
import PlanLimitsSync from './core/upload/PlanLimitsSync'
import { getGuestLimits, getPlanLimits } from './core/upload/planLimits'
import { getTraceParent } from './core/traceparent'
import i18n from './core/i18n/init'
import StagingList from './features/landing/StagingList'
import LifecycleSection from './features/landing/LifecycleSection'
import RecipientPreviewSection from './features/landing/RecipientPreviewSection'
import CollectSection from './features/landing/CollectSection'
import PlansSection from './features/landing/PlansSection'
import FaqSection from './features/landing/FaqSection'
import SiteFooter from './features/landing/SiteFooter'
import { FeatureGate } from './core/features/FeatureGate'
import { useFeatureGate } from './core/features/featureGates'
import { sendFlow, useLandingRows, useLeaveWarning, useSendFlow } from './features/landing/sendFlowStore'
import AuthPage from './features/auth/AuthPage'
import MagicLinkRedeemPage from './features/auth/MagicLinkRedeemPage'
import { matchAccountPath, matchAccountRoot, matchMagicLinkRedeem } from './features/auth/authRoute'
import ProfilePage from './features/profile/ProfilePage'
import { matchProfilePath, PROFILE_PATH } from './features/profile/profileRoute'
import { matchPlanPath } from './features/billing/planRoute'
import FilesPage from './features/files/FilesPage'
import { FILES_PATH, matchFilesPath } from './features/files/filesRoute'
import CreateAlbumPage from './features/albums/CreateAlbumPage'
import AlbumPage from './features/albums/AlbumPage'
import ContributePage from './features/albums/ContributePage'
import { matchAlbumDetailPath, matchAlbumPath, matchContributePath, matchNewAlbumPath } from './features/albums/albumsRoute'
import { matchDocumentTrackingPath, matchFinalPartyPath, matchNewDocumentPath, matchSignerPath } from './features/documents/documentsRoute'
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
import { matchNewOrgPath, matchOrgAuditPath, matchOrgInvitePath, matchOrgMembersPath, matchOrgSecurityPath, matchOrgSettingsPath, matchOrgWorkspacesPath, matchSsoTestPath } from './features/org/orgRoute'
import { matchLinkPath } from './features/recipient/recipientRoute'
import { matchUnsubscribePath } from './features/unsubscribe/unsubscribeRoute'
import { RouteTitle } from './routeTitle'
import AppErrorBoundary from './features/errors/AppErrorBoundary'
import ErrorScreen from './features/errors/ErrorScreen'

// US-030-01: the document pages load on demand to keep the landing payload inside its budget (TA-8.4).
const PlanPage = lazy(() => import('./features/billing/PlanPage')) // T-040-04-02: off the landing path (TA-8.4)
const CreateOrgPage = lazy(() => import('./features/org/CreateOrgPage')) // T-040-01-02: off the landing path (TA-8.4)
const AlbumDetailPage = lazy(() => import('./features/albums/AlbumDetailPage')) // T-036-02-02: off the landing path (TA-8.4)
const OrgSettingsPage = lazy(() => import('./features/org/OrgSettingsPage'))
const OrgMembersPage = lazy(() => import('./features/org/OrgMembersPage')) // T-040-02-02
const OrgAuditPage = lazy(() => import('./features/org/OrgAuditPage')) // T-040-03-02
const OrgSecurityPage = lazy(() => import('./features/org/OrgSecurityPage')) // T-038-01
const SsoTestResultPage = lazy(() => import('./features/org/SsoTestResultPage')) // T-038-01
const WorkspacesPage = lazy(() => import('./features/org/WorkspacesPage')) // T-043-01-02: off the landing path (TA-8.4)
const OrgInvitePage = lazy(() => import('./features/org/OrgInvitePage'))
const CreateDocumentPage = lazy(() => import('./features/documents/CreateDocumentPage'))
const DocumentTrackingPage = lazy(() => import('./features/documents/DocumentTrackingPage'))
const SignerPage = lazy(() => import('./features/documents/SignerPage')) // US-031-04
const FinalPartyPage = lazy(() => import('./features/documents/FinalPartyPage')) // US-033-02

/** Pages that empty the shared upload store on mount (collect, album contribute, album detail). */
const emptiesUploadStore = (pathname: string): boolean =>
  matchCollectPath(pathname) !== null || matchContributePath(pathname) !== null || matchAlbumDetailPath(pathname) !== null || matchNewDocumentPath(pathname)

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

  // T-064-05-02 (spec 5.5): the leave warning. L-1: a browser warning while a transfer is being made; L-3: Back or Forward to a
  // contributor or album page (it empties the shared upload store on mount) asks first; L-2: every other in-app page change asks nothing.
  const warn = useLeaveWarning()
  const flowState = useSendFlow((st) => st.flow.s)
  const sendingWorkspace = useSendFlow((st) => st.workspace) // T-040-04-03: the re-send screen shows who the member sends as
  useSendFlow((st) => st.limitsTick) // T-040-04-02: re-render so StagingList gets the limits of the attribution in force
  const warnRef = useRef(warn)
  warnRef.current = warn
  const shownRef = useRef(typeof window === 'undefined' ? '/' : window.location.pathname + window.location.search)
  const [leaveTarget, setLeaveTarget] = useState<string | null>(null)

  useEffect(() => {
    const onPop = () => {
      const next = window.location.pathname
      if (emptiesUploadStore(next) && warnRef.current && !emptiesUploadStore(shownRef.current.split('?')[0])) {
        // L-3: put the shown page back (the URL already changed), leave that page in place and ask.
        const target = next + window.location.search
        window.history.pushState('', '', shownRef.current)
        setLeaveTarget(target)
        return
      }
      shownRef.current = window.location.pathname + window.location.search
      setPathname(window.location.pathname)
      setSearch(window.location.search)
    }
    window.addEventListener('popstate', onPop)
    return () => window.removeEventListener('popstate', onPop)
  }, [])

  // L-1: the listener exists only while it is needed.
  useEffect(() => {
    if (!warn) return
    const onBeforeUnload = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = '' }
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => window.removeEventListener('beforeunload', onBeforeUnload)
  }, [warn])

  // The signed-in user: a change while an early Send waits turns it off (S-14); the store also reads the plan once per session.
  useEffect(() => { sendFlow.setSession(session?.userId ?? null) }, [session?.userId])

  // T-014-05 (AC-014-3): components read i18n.t during render — re-render the tree when the language switches.
  const [, setLanguage] = useState(() => i18n.language)
  useEffect(() => {
    const onChange = (lng: string) => setLanguage(lng)
    i18n.on('languageChanged', onChange)
    return () => i18n.off('languageChanged', onChange)
  }, [])

  const linkId = matchLinkPath(pathname)
  const collectLinkId = matchCollectPath(pathname)
  const albumLinkId = matchAlbumPath(pathname) // US-034-02
  const contribute = matchContributePath(pathname) // US-036-01
  const albumDetailId = matchAlbumDetailPath(pathname) // US-036-01
  const documentTrackingLinkId = matchDocumentTrackingPath(pathname) // US-030-01
  const signer = matchSignerPath(pathname) // US-031-04
  const finalParty = matchFinalPartyPath(pathname) // US-033-02
  const dashboardCollectionId = matchCollectionDashboardPath(pathname) // US-027-01
  const unsubscribeToken = matchUnsubscribePath(pathname)
  const magicLinkToken = matchMagicLinkRedeem(pathname, search)
  // T-010-03 (FR-010-4): re-send route — /resend/{originalTransferId}; requires a signed-in user (T-010-01 owner scope).
  const resendTransferId = matchResendPath(pathname)
  // T-011-10 (FR-011-2): admin console — /admin/{screen}; role gating happens inside AdminShell via /auth/me.
  const adminScreen = matchAdminPath(pathname)
  // T-040-01-02 (F-ENT-003): organization create + settings — /org/new, /org/{orgId}; session-gated.
  const orgSettingsId = matchOrgSettingsPath(pathname)
  const orgMembersId = matchOrgMembersPath(pathname) // T-040-02-02: /org/{orgId}/members; /orgs/invite is the invite email target
  const orgAuditId = matchOrgAuditPath(pathname) // T-040-03-02: /org/{orgId}/audit
  const orgSecurityId = matchOrgSecurityPath(pathname) // T-038-01: /org/{orgId}/security
  const orgWorkspacesId = matchOrgWorkspacesPath(pathname) // T-043-01-02: /org/{orgId}/workspaces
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
  // T-064-05-02: the landing owns its rows; the explanation bands show only while it has none and no sent screen is up.
  const landingRowCount = useLandingRows().length
  // US-062-04 (AC-062-4.2): store read only (the section's FeatureGate kicks the fetch); the header link follows the section.
  const collectOn = useFeatureGate('feature.collect')
  const landingBands = pathname === '/' && landingRowCount === 0 && flowState !== 'Sent'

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
    if (!matchNewCollectionPath(window.location.pathname) && !matchNewAlbumPath(window.location.pathname) && !matchAlbumDetailPath(window.location.pathname) && !matchNewDocumentPath(window.location.pathname) && matchDocumentTrackingPath(window.location.pathname) === null && !matchPlanPath(window.location.pathname) && !matchNewOrgPath(window.location.pathname) && !matchOrgInvitePath(window.location.pathname)) goHome()
  }, [])

  // Emailed-link redeem: MagicLinkRedeemPage has already REPLACED the /auth?ml=<token> entry with '/' (no push, so Back
  // never re-lands on the consumed link); only the session + the popstate refresh are left to do here.
  const handleRedeemed = useCallback((p: StoredProfile) => {
    setSession(p)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }, [])

  // US-038-02: a work-account sign-in came back signed in (the wa.session cookie is already set). REPLACE the /account?sso= entry
  // with My Files so Back never lands on the consumed result, then refresh through popstate.
  const handleSsoSignedIn = useCallback((p: StoredProfile) => {
    setSession(p)
    window.history.replaceState({}, '', FILES_PATH)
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

  // S-16: the session check before finalize found the session gone — drop the local copy only.
  const sessionLostTick = useSendFlow((st) => st.sessionLostTick)
  useEffect(() => { if (sessionLostTick > 0) handleSessionExpired() }, [sessionLostTick]) // handleSessionExpired only touches setters

  // S-29: leaving `/` after the sent screen was shown starts the next transfer empty.
  const sentShown = useRef(false)
  useEffect(() => {
    if (flowState !== 'Sent') { sentShown.current = false; return }
    if (pathname === '/') { sentShown.current = true; return }
    if (sentShown.current) { sentShown.current = false; sendFlow.pathLeftAfterSent() }
  }, [flowState, pathname])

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
            <Suspense fallback={null}><PlanPage userId={session.userId} /></Suspense>
          ) : session && matchFilesPath(pathname) ? (
            <FilesPage onNewTransfer={goHome} />
          ) : session && resendTransferId !== null ? (
            // T-010-03 (FR-010-4): re-send screen — the ORIGINAL transfer's ID from My Files rows; endpoint 16 mints a new draft.
            <ReSendScreen originalTransferId={resendTransferId} onUpload={goHome} workspaceName={sendingWorkspace?.name} workspaceMaxEmails={sendingWorkspace?.plan?.maxEmails} />
          ) : session && adminScreen !== null ? (
            // T-011-10 (FR-011-2): admin console — gated on session like files/profile; role gating inside AdminShell via /auth/me.
            <AdminShell screen={adminScreen} onSessionExpired={handleSessionExpired} />
          ) : matchNewOrgPath(pathname) ? (
            // T-040-01-02: "Create organization" — a guest gets the sign-in page first.
            session ? <Suspense fallback={null}><CreateOrgPage userId={session.userId} onNavigate={navigate} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : orgSettingsId !== null ? (
            session ? <Suspense fallback={null}><OrgSettingsPage key={orgSettingsId} userId={session.userId} orgId={orgSettingsId} onNavigate={navigate} onSessionExpired={handleSessionExpired} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : orgMembersId !== null ? (
            session ? <Suspense fallback={null}><OrgMembersPage key={orgMembersId} profile={session} orgId={orgMembersId} onNavigate={navigate} onSessionExpired={handleSessionExpired} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : orgAuditId !== null ? (
            session ? <Suspense fallback={null}><OrgAuditPage key={orgAuditId} userId={session.userId} orgId={orgAuditId} onNavigate={navigate} onSessionExpired={handleSessionExpired} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : orgWorkspacesId !== null ? (
            session ? <Suspense fallback={null}><WorkspacesPage key={orgWorkspacesId} userId={session.userId} orgId={orgWorkspacesId} onNavigate={navigate} onSessionExpired={handleSessionExpired} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : orgSecurityId !== null ? (
            session ? <Suspense fallback={null}><OrgSecurityPage key={orgSecurityId} userId={session.userId} orgId={orgSecurityId} onNavigate={navigate} onSessionExpired={handleSessionExpired} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : matchSsoTestPath(pathname) ? (
            // T-038-01: the test sign-in popup lands here; it only relays a query value, so no session gate.
            <Suspense fallback={null}><SsoTestResultPage /></Suspense>
          ) : matchOrgInvitePath(pathname) ? (
            // T-040-02-02: the invite email target; a guest signs in inside the page so the in-memory token survives.
            <Suspense fallback={null}><OrgInvitePage session={session} onSignedIn={handleSignedIn} onSessionExpired={handleSessionExpired} onNavigate={navigate} /></Suspense>
          ) : matchNewCollectionPath(pathname) ? (
            // US-025-01 (F-COL-001): create-collection screen; a signed-out visitor gets the sign-in card.
            session ? <CreateCollectionPage /> : <AuthPage onSignedIn={handleSignedIn} />
          ) : matchNewAlbumPath(pathname) ? (
            // US-034-01 (F-ALB-001): create-album screen; a signed-out visitor gets the sign-in card.
            session ? <CreateAlbumPage /> : <AuthPage onSignedIn={handleSignedIn} />
          ) : albumDetailId !== null ? (
            // US-036-01: the owner's album page; a signed-out visitor gets the sign-in card.
            session ? <Suspense fallback={null}><AlbumDetailPage key={albumDetailId} id={albumDetailId} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : matchNewDocumentPath(pathname) ? (
            // US-030-01 (F-SGN-001): send-a-document screen; a signed-out visitor gets the sign-in card.
            session ? <Suspense fallback={null}><CreateDocumentPage /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : signer !== null ? (
            // US-031-04: the signer's page — no session needed, the token in the path is the permission.
            <Suspense fallback={null}><SignerPage key={signer.token} linkId={signer.linkId} token={signer.token} /></Suspense>
          ) : finalParty !== null ? (
            // US-033-02: a party's final-document page — no session needed, the token in the path is the permission.
            <Suspense fallback={null}><FinalPartyPage key={finalParty.token} linkId={finalParty.linkId} token={finalParty.token} /></Suspense>
          ) : documentTrackingLinkId !== null ? (
            // US-030-01: the sender's tracking page; a signed-out visitor gets the sign-in card.
            session ? <Suspense fallback={null}><DocumentTrackingPage key={documentTrackingLinkId} linkId={documentTrackingLinkId} /></Suspense> : <AuthPage onSignedIn={handleSignedIn} />
          ) : dashboardCollectionId !== null ? (
            // US-027-01 (F-COL-003): the owner's submissions dashboard; a signed-out visitor gets the sign-in card.
            session ? <CollectionDashboardPage collectionId={dashboardCollectionId} /> : <AuthPage onSignedIn={handleSignedIn} />
          ) : matchAccountPath(pathname) ? (
            // Signed-out guest keeps the sign-in card; /account/profile with no session falls
            // through here too (it still matches ACCOUNT_PATH_RE — order above is what wins).
            // A signed-in /account no longer reaches this branch (T-060-04-01).
            <AuthPage onSignedIn={handleSignedIn} onSsoSignedIn={handleSsoSignedIn} />
          ) : collectLinkId !== null ? (
            // US-025-02 (AC-025-2): guest collection page — no session needed.
            <CollectPage linkId={collectLinkId} resubmit={isResubmit(search)} />
          ) : contribute !== null ? (
            // US-036-01: the contributor page — no session needed, the token in the path is the permission.
            <ContributePage key={contribute.token} linkId={contribute.linkId} token={contribute.token} />
          ) : albumLinkId !== null ? (
            // US-034-02: guest album page with the password gate — no session needed.
            <AlbumPage key={albumLinkId} linkId={albumLinkId} />
          ) : linkId !== null ? (
            <RecipientPage linkId={linkId} />
          ) : pathname === '/' ? (
            <>
              {/* Signed-in users pre-check uploads against their own plan; guests keep the Free defaults. Landing-only so other routes make no extra request. */}
              <PlanLimitsSync signedIn={session !== null} onLoaded={() => { setLimitsVersion((v) => v + 1); sendFlow.limitsChanged() }} />
              {/* T-064-05-02: the landing flow (drop zone, files, details, waiting panel, sent screen) is one component that is always shown on `/`: it owns the window drop and paste. */}
              <StagingList guest={session === null} toast={deleteToast} limits={getPlanLimits()} />
              {/* US-062-02 (EC-062-2.1): explanatory bands only on the empty landing; they unmount once a file is staged. */}
              {landingBands && (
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
          {leaveTarget !== null && (
            // L-3: the question stands on the page that is shown; Stay changes nothing.
            <ConfirmDialog
              titleId="lf-leave-title"
              title={i18n.t('landing.flow.leaveTitle')}
              error={null}
              cancelLabel={i18n.t('landing.flow.stay')}
              confirmLabel={i18n.t('landing.flow.leave')}
              confirmClassName="pf-modal-confirm"
              onClose={() => setLeaveTarget(null)}
              onConfirm={async () => {
                const target = leaveTarget
                setLeaveTarget(null)
                sendFlow.leave() // S-31
                // The guard reads the warning from the last render, so the page change is made here, not through popstate.
                window.history.pushState('', '', target)
                shownRef.current = target
                setPathname(window.location.pathname)
                setSearch(window.location.search)
              }}
            >
              <p className="pf-modal-copy">{i18n.t(flowState === 'Finalizing' || flowState === 'Sending' || flowState === 'Unconfirmed' ? 'landing.flow.leaveSending' : 'landing.flow.leaveEditing')}</p>
            </ConfirmDialog>
          )}
          {/* US-062-05 (AC-062-5.1/5.2): guest footer at the end of the scrolling content (not pinned); signed-in users set language in Profile. */}
          {session === null && <SiteFooter />}
        </main>
      </>
    </AppErrorBoundary>
  )
}
