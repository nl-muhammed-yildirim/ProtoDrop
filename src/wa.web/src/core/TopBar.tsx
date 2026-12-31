import { useEffect, useRef, useState, type FocusEvent, type MouseEvent } from 'react'

import { ADMIN_OVERVIEW_PATH } from '../features/admin/adminRoute'
import { PLAN_PATH } from '../features/billing/planRoute'
import { FILES_PATH } from '../features/files/filesRoute'
import { knownOrg } from '../features/org/orgMemory'
import { NEW_ORG_PATH, orgSettingsPath } from '../features/org/orgRoute'
import { PROFILE_PATH } from '../features/profile/profileRoute'
import type { StoredProfile } from './auth/session'
import { useAdminRole } from './auth/useAdminRole'
import i18n from './i18n/init'
import { isPlainLeftClick } from './ui/linkClick'

interface TopBarProps {
  profile: StoredProfile | null
  /** Current location pathname — drives aria-current on the nav links (AC-060-1.4). */
  pathname: string
  /** In-app navigation (pushState + popstate, owned by App) for plain clicks on the links. */
  onNavigate: (path: string) => void
  onNavigateAccount: () => void
  onThemeChange: (t: 'system' | 'light' | 'dark') => void
  onSignOut: () => void
  /** US-062-04: landing Collect anchor; App passes true only while feature.collect is on and the section is rendered. */
  collectLink?: boolean
}

/**
 * T-008-03 (UI-Reference §5.5): app-wide top bar at every route.
 *
 * Left wordmark "ProtoDrop" (--fs-small, weight 600). Right = guest "Sign in" button OR avatar circle
 * (initial of displayName/email, --accent-soft bg) that opens the account panel (T-060-02-01, FR-060-2).
 *
 * T-060-01-01 (FR-060-1): the wordmark is a link to "/"; signed-in users also get My files + New transfer links, the
 * one for the current route carries aria-current="page". Links are real anchors: plain clicks navigate in-app via
 * onNavigate, modified clicks (new tab/window) are left to the browser (EC-060-1.2).
 *
 * T-060-02-01: the panel is a disclosure (native links and buttons in Tab order, no role="menu"): the user's name,
 * Profile, Plan and billing, Admin (staff only), a System/Light/Dark toggle group and Sign out. Escape, a click
 * outside (transparent backdrop) or Tab leaving close it; see AccountMenu.
 *
 * TopBar fires callbacks only; App owns route + session mutation (UnsubscribePage handleGo pattern).
 */
export function TopBar({ profile, pathname, onNavigate, onNavigateAccount, onThemeChange, onSignOut, collectLink }: TopBarProps) {
  const follow = (path: string) => (e: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    onNavigate(path)
  }

  const collectAnchor = collectLink ? <a className="tb-link tb-collect" href="#lp-collect">{i18n.t('topbar.nav.collect')}</a> : null

  return (
    <header className="tb" aria-label={i18n.t('topbar.header.ariaLabel')}>
      {/* eslint-disable-next-line no-restricted-syntax -- brand name (proper noun), not translated. */}
      <a className="tb-wordmark" href="/" onClick={follow('/')}>ProtoDrop</a>
      {profile ? (
        <>
        <nav className="tb-nav" aria-label={i18n.t('topbar.nav.ariaLabel')}>
          <a className="tb-link" href={FILES_PATH} aria-current={pathname === FILES_PATH ? 'page' : undefined} onClick={follow(FILES_PATH)}>{i18n.t('topbar.nav.myFiles')}</a>
          <a className="tb-link tb-new" href="/" aria-current={pathname === '/' ? 'page' : undefined} onClick={follow('/')}>{i18n.t('topbar.nav.newTransfer')}</a>
        </nav>
        {collectAnchor}
        <AccountMenu key={profile.userId} profile={profile} pathname={pathname} onNavigate={onNavigate} onThemeChange={onThemeChange} onSignOut={onSignOut} />
        </>
      ) : (
        <>
        {collectAnchor}
        <button type="button" className="tb-signin" onClick={onNavigateAccount}>{i18n.t('auth.signIn.tab')}</button>
        </>
      )}
    </header>
  )
}

const THEMES = ['system', 'light', 'dark'] as const
const MENU_ID = 'tb-account-menu'
const SIGN_OUT_HELP_ID = 'tb-signout-help'

interface AccountMenuProps {
  profile: StoredProfile
  pathname: string
  onNavigate: (path: string) => void
  onThemeChange: (t: 'system' | 'light' | 'dark') => void
  onSignOut: () => void
}

/**
 * T-060-02-01 (FR-060-2): avatar + account disclosure panel. Keyboard/focus contract (AC-060-2.2): Escape, a click on
 * the transparent backdrop, or a plain link activation closes it and focuses the avatar; Tab leaving the wrapper closes
 * it without pulling focus back; arrow keys are not handled. The caller keys it by userId so a user switch resets the
 * Admin lookup (EC-060-2.2).
 */
function AccountMenu({ profile, pathname, onNavigate, onThemeChange, onSignOut }: AccountMenuProps) {
  const [open, setOpen] = useState(false)
  const wrapRef = useRef<HTMLDivElement>(null)
  const avatarRef = useRef<HTMLButtonElement>(null)
  const { isAdmin, canCreateOrg, orgId: memberOrgId, load } = useAdminRole(profile.userId)
  const orgId = knownOrg(profile.userId)?.id ?? memberOrgId // T-040-01-03: the primary organization from this tab's list or GET /orgs, if any

  const close = (options?: FocusOptions) => {
    setOpen(false)
    avatarRef.current?.focus(options)
  }

  const toggle = () => {
    if (!open) load()
    setOpen(!open)
    avatarRef.current?.focus()
  }

  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented || e.isComposing) return
      setOpen(false)
      avatarRef.current?.focus()
    }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [open])

  // A route change (Back/Forward) closes the panel; focus is rescued only when it was inside.
  // Acts only on a real change: on mount (and StrictMode's replay) it must not close a panel opened by an early click.
  const lastPath = useRef(pathname)
  useEffect(() => {
    if (lastPath.current === pathname) return
    lastPath.current = pathname
    if (wrapRef.current?.contains(document.activeElement)) avatarRef.current?.focus({ preventScroll: true })
    setOpen(false)
  }, [pathname])

  const onBlur = (e: FocusEvent<HTMLDivElement>) => {
    if (e.relatedTarget && !e.currentTarget.contains(e.relatedTarget)) setOpen(false)
  }

  const follow = (path: string) => (e: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    close()
    onNavigate(path)
  }
  const current = (path: string) => (pathname === path ? 'page' : undefined)

  const name = profile.displayName.trim() || profile.email

  return (
    <div ref={wrapRef} className="tb-avatar-wrap" onBlur={onBlur}>
      <button ref={avatarRef} type="button" className="tb-avatar" aria-label={`${i18n.t('topbar.menu.ariaLabel')}: ${name}`} aria-expanded={open} aria-controls={open ? MENU_ID : undefined} onClick={toggle}>
        <span aria-hidden="true">{name.charAt(0)}</span>
      </button>
      {open && (
        <>
          <div className="tb-menu-backdrop" aria-hidden="true" onClick={() => close({ preventScroll: true })} />
          <div id={MENU_ID} className="tb-dropdown" role="group" aria-label={i18n.t('topbar.menu.ariaLabel')}>
            <p className="tb-menu-name">{name}</p>
            <a className="tb-dropdown-row" href={PROFILE_PATH} aria-current={current(PROFILE_PATH)} onClick={follow(PROFILE_PATH)}>{i18n.t('profile.page.heading')}</a>
            <a className="tb-dropdown-row" href={PLAN_PATH} aria-current={current(PLAN_PATH)} onClick={follow(PLAN_PATH)}>{i18n.t('topbar.menu.planBilling')}</a>
            {orgId !== null ? (
              <a className="tb-dropdown-row" href={orgSettingsPath(orgId)} aria-current={current(orgSettingsPath(orgId))} onClick={follow(orgSettingsPath(orgId))}>{i18n.t('topbar.menu.organization')}</a>
            ) : canCreateOrg && (
              <a className="tb-dropdown-row" href={NEW_ORG_PATH} aria-current={current(NEW_ORG_PATH)} onClick={follow(NEW_ORG_PATH)}>{i18n.t('topbar.menu.createOrg')}</a>
            )}
            {isAdmin && (
              <a className="tb-dropdown-row" href={ADMIN_OVERVIEW_PATH} aria-current={current(ADMIN_OVERVIEW_PATH)} onClick={follow(ADMIN_OVERVIEW_PATH)}>{i18n.t('topbar.menu.admin')}</a>
            )}
            <div className="tb-theme" role="group" aria-labelledby="tb-theme-label">
              <span id="tb-theme-label" className="tb-theme-label">{i18n.t('profile.theme.label')}</span>
              <div className="tb-theme-options">
                {THEMES.map((t) => (
                  <button key={t} type="button" className="tb-theme-option" aria-pressed={profile.theme === t} onClick={(e) => { e.currentTarget.focus(); onThemeChange(t) }}>{i18n.t(`profile.theme.${t}`)}</button>
                ))}
              </div>
            </div>
            <button type="button" className="tb-dropdown-row" aria-describedby={orgId !== null ? SIGN_OUT_HELP_ID : undefined} onClick={onSignOut}>{i18n.t('topbar.menu.signOut')}</button>
            {orgId !== null && <p id={SIGN_OUT_HELP_ID} className="tb-signout-help">{i18n.t('topbar.menu.signOutHelp')}</p>}
          </div>
        </>
      )}
    </div>
  )
}

export default TopBar
