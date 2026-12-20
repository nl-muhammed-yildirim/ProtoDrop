import { useEffect, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import i18n from '../../core/i18n/init'
import AdminErasuresPage from './AdminErasuresPage'
import AdminFlagsPage from './AdminFlagsPage'
import AdminOverviewPage from './AdminOverviewPage'
import AdminSuppressionsPage from './AdminSuppressionsPage'
import AdminTransfersPage from './AdminTransfersPage'
import AdminUsersPage from './AdminUsersPage'
import { ADMIN_NAV_ITEMS } from './adminRoute'
import type { AdminScreen } from './adminRoute'
import { getTraceParent } from '../../core/traceparent'

interface AdminShellProps {
  screen: AdminScreen
  /** T-060-04-01: called before "Go to sign in" navigates, so App drops its stale local session (else /account would redirect to the profile). */
  onSessionExpired?: () => void
}

// T-011-03 (FR-011-2): fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AuthPage + FilesPage precedent).

type RoleState =
  | { kind: 'loading' }
  | { kind: 'signed-in'; role: 'SuperAdmin' | 'Operator' }
  | { kind: 'not-signed-in' }   // 401 UNAUTHENTICATED or 404 NOT_FOUND (valid cookie, no user row)
  | { kind: 'forbidden' }       // problem code FORBIDDEN — non-admin

/**
 * T-011-10 (FR-011-2): admin layout — left nav with all six items + role badge from /auth/me.
 * Role comes ONLY from GET /auth/me (T-011-01 gate) — the client session has NO role field.
 * Non-admins hitting /admin/* land on "Not an admin" instead of breaking the account fallback chain.
 */
export function AdminShell({ screen, onSessionExpired }: AdminShellProps) {
  const [roleState, setRoleState] = useState<RoleState>({ kind: 'loading' })

  useEffect(() => {
    const loadRole = async () => {
      try {
        const res = await fetch(`${API_BASE}/auth/me`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
        if (res.ok) {
          const body = (await res.json()) as { role?: string }
          if (body.role === 'superadmin') setRoleState({ kind: 'signed-in', role: 'SuperAdmin' })
          else if (body.role === 'operator') setRoleState({ kind: 'signed-in', role: 'Operator' })
          else setRoleState({ kind: 'forbidden' }) // role key absent — non-admin
          return
        }
        // Problem+JSON body: 401 UNAUTHENTICATED / 404 NOT_FOUND → sign-in prompt; FORBIDDEN → not an admin.
        let code = ''
        try {
          const body = (await res.json()) as { code?: string }
          if (body.code) code = body.code
        } catch {
          // Defensive fallback for non-JSON responses.
        }
        if (code === 'FORBIDDEN') setRoleState({ kind: 'forbidden' })
        else setRoleState({ kind: 'not-signed-in' })
      } catch {
        setRoleState({ kind: 'not-signed-in' })
      }
    }
    void loadRole()
  }, [])

  const navigate = (path: string) => {
    window.history.pushState('', '', path)
    window.dispatchEvent(new PopStateEvent('popstate')) // App's popstate listener updates pathname.
  }

  if (roleState.kind === 'loading') {
    return <div className="ad-loading">{i18n.t('admin.shell.loading')}</div>
  }

  if (roleState.kind === 'not-signed-in') {
    return (
      <section className="ad-prompt" aria-labelledby="ad-prompt-signin">
        <h1 id="ad-prompt-signin" className="ad-prompt-h1">{i18n.t('admin.shell.signInTitle')}</h1>
        <p className="ad-prompt-text">{i18n.t('admin.shell.signInBody')}</p>
        <button type="button" className="au-ghost-btn" onClick={() => { onSessionExpired?.(); navigate('/account') }}>
          {i18n.t('admin.shell.signInAction')}
        </button>
      </section>
    )
  }

  if (roleState.kind === 'forbidden') {
    return (
      <section className="ad-prompt" aria-labelledby="ad-prompt-forbidden">
        <h1 id="ad-prompt-forbidden" className="ad-prompt-h1">{i18n.t('admin.shell.forbiddenTitle')}</h1>
        <p className="ad-prompt-text">{i18n.t('admin.shell.forbiddenBody')}</p>
      </section>
    )
  }

  return (
    <div className="ad-layout">
      <nav className="ad-nav" aria-label={i18n.t('admin.nav.label')}>
        {ADMIN_NAV_ITEMS.map((item) => (
          <a
            key={item.path}
            href={item.path}
            className="ad-nav-item"
            aria-current={item.screen === screen ? 'page' : undefined}
            onClick={(e) => {
              if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return // new tab / window stays native
              e.preventDefault()
              navigate(item.path)
            }}
          >
            {i18n.t(item.labelKey)}
          </a>
        ))}
      </nav>
      <div className="ad-content">
        <div className="ad-header">
          <span className="ad-badge">{roleState.role}</span>
        </div>
        {screen === 'overview' ? (
          <AdminOverviewPage />
        ) : screen === 'transfers' ? (
          <AdminTransfersPage role={roleState.role} />
        ) : screen === 'users' ? (
          <AdminUsersPage role={roleState.role} />
        ) : screen === 'flags' ? (
          <AdminFlagsPage role={roleState.role} />
        ) : screen === 'suppressions' ? (
          <AdminSuppressionsPage role={roleState.role} />
        ) : (
          <AdminErasuresPage />
        )}
      </div>
    </div>
  )
}

export default AdminShell
