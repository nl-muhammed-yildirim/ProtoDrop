import { useEffect, useState } from 'react'
import type { ReactElement, ReactNode } from 'react'

import i18n from '../../core/i18n/init'
import './memberStrings'
import { knownOrg, loadMyOrgs } from './orgMemory'

interface MyOrgGateProps {
  userId: string
  orgId: string
  onSessionExpired?: () => void
  children: ReactNode
}

type Phase = 'loading' | 'ready' | 'failed'

/**
 * T-040-01-03 (F-ENT-003, FR-040-1): a cache hit renders the page at once; a miss (reload, new tab, invited member) reads
 * GET /orgs once, then renders. The page's own "unavailable" panel covers an organization the list does not contain.
 * A hit is not revalidated; the server stays the authority on every action.
 */
export default function MyOrgGate({ userId, orgId, onSessionExpired, children }: MyOrgGateProps): ReactElement {
  const [phase, setPhase] = useState<Phase>(() => (knownOrg(userId, orgId) !== null ? 'ready' : 'loading'))

  useEffect(() => {
    if (phase !== 'loading') return
    const ac = new AbortController()
    void loadMyOrgs(userId, ac.signal).then((outcome) => {
      if (ac.signal.aborted) return
      if (outcome.kind === 'ok') setPhase('ready')
      else if (outcome.kind === 'sessionExpired' && onSessionExpired !== undefined) onSessionExpired()
      else setPhase('failed')
    })
    return () => ac.abort()
  }, [userId, orgId])

  if (phase === 'ready') return <>{children}</>
  if (phase === 'loading') {
    return (
      <div className="cc">
        <div className="cc-card og-loading">
          <p className="cc-gate" role="status">{i18n.t('org.settings.loading')}</p>
        </div>
      </div>
    )
  }
  return (
    <div className="cc">
      <div className="cc-card og-unavailable">
        <p className="cc-gate" role="alert">{i18n.t('org.settings.loadFailed')}</p>
      </div>
    </div>
  )
}
