import { useEffect, useState } from 'react'

import i18n from '../../core/i18n/init'
import { getTraceParent } from '../../core/traceparent'
import { matchUnsubscribePath } from './unsubscribeRoute'

interface UnsubscribePageProps {
  token: string
}

/**
 * T-006-03 (FR-006-5): unsubscribe landing page at /unsubscribe/{token}. Calls GET /unsubscribe/{token} on mount;
 * success or 404 both show the same card (don't leak detail). Button navigates to / via replaceState + popstate.
 * T-067-03-01 (US-067-03): state card says what stops (transfer emails from this sender, AC-067-3.3); the token
 * entry is replaced by / on mount so it never stays in the address bar or history (EC-067-3.1).
 */
export function UnsubscribePage({ token }: UnsubscribePageProps) {
  const [done, setDone] = useState(false)

  useEffect(() => {
    // EC-067-3.1: replace (not push); App keeps its own pathname state, so this card stays mounted. A reload lands on home.
    if (matchUnsubscribePath(window.location.pathname) !== null) window.history.replaceState(null, '', '/')
    let cancelled = false
    fetch(`/unsubscribe/${token}`, { headers: { traceparent: getTraceParent() } })
      .then(() => { if (!cancelled) setDone(true) })
      .catch(() => { if (!cancelled) setDone(true) }) // 404 or network error → still show the card (no leak)
    return () => { cancelled = true }
  }, [token])

  const handleGo = () => {
    // The mount effect already replaced the URL with /; replace again so no duplicate history entry is added.
    window.history.replaceState(null, '', '/')
    window.dispatchEvent(new PopStateEvent('popstate'))
  }

  if (!done) {
    return (
      <section className="au au-state uns" aria-busy="true">
        <div className="au-card">
          <p className="au-state-body" role="status">{i18n.t('unsubscribe.page.loading')}</p>
        </div>
      </section>
    )
  }

  return (
    <section className="au au-state uns" aria-labelledby="uns-title">
      <div className="au-card">
        <h1 id="uns-title" className="au-state-title">{i18n.t('unsubscribe.page.title')}</h1>
        <p className="au-state-body">{i18n.t('unsubscribe.page.body')}</p>
        <button type="button" className="btn-secondary au-state-action" onClick={handleGo}>
          {i18n.t('unsubscribe.page.home')}
        </button>
      </div>
    </section>
  )
}

export default UnsubscribePage
