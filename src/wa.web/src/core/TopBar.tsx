import { useState, type MouseEvent } from 'react'

import { FILES_PATH } from '../features/files/filesRoute'
import type { StoredProfile } from './auth/session'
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
}

/**
 * T-008-03 (UI-Reference §5.5): app-wide top bar at every route.
 *
 * Left wordmark "ProtoDrop" (--fs-small, weight 600). Right = guest "Sign in" button OR avatar circle
 * (initial of displayName/email, --accent-soft bg) with dropdown rows Profile / theme select
 * (system/light/dark — T-008-07 live-wired via PATCH /auth/me) / Sign out.
 *
 * T-060-01-01 (FR-060-1): the wordmark is a link to "/"; signed-in users also get My files + New transfer links, the
 * one for the current route carries aria-current="page". Links are real anchors: plain clicks navigate in-app via
 * onNavigate, modified clicks (new tab/window) are left to the browser (EC-060-1.2).
 *
 * TopBar fires callbacks only; App owns route + session mutation (UnsubscribePage handleGo pattern).
 */
export function TopBar({ profile, pathname, onNavigate, onNavigateAccount, onThemeChange, onSignOut }: TopBarProps) {
  const [menuOpen, setMenuOpen] = useState(false)

  const follow = (path: string) => (e: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    onNavigate(path)
  }

  const initial = (profile ? profile.displayName : '').trim().charAt(0) || (profile ? profile.email.charAt(0) : '')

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
        <div className="tb-avatar-wrap">
          <button type="button" className="tb-avatar" onClick={() => setMenuOpen((v) => !v)} aria-haspopup="menu" aria-expanded={menuOpen}>
            {initial}
          </button>
          {menuOpen && (
            <div className="tb-dropdown" role="menu">
              <button type="button" className="tb-dropdown-row" role="menuitem" onClick={() => onNavigateAccount()}>{i18n.t('profile.page.heading')}</button>
              <select className="tb-theme-select" value={profile.theme} aria-label={i18n.t('profile.theme.label')} onChange={(e) => onThemeChange(e.target.value as 'system' | 'light' | 'dark')} onClick={() => setMenuOpen(false)}>
                <option value="system">{i18n.t('profile.theme.system')}</option>
                <option value="light">{i18n.t('profile.theme.light')}</option>
                <option value="dark">{i18n.t('profile.theme.dark')}</option>
              </select>
              <button type="button" className="tb-dropdown-row" role="menuitem" onClick={onSignOut}>{i18n.t('topbar.menu.signOut')}</button>
            </div>
          )}
        </div>
        </>
      ) : (
        <button type="button" className="tb-signin" onClick={onNavigateAccount}>{i18n.t('auth.signIn.tab')}</button>
      )}
    </header>
  )
}

export default TopBar
