import { useEffect, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import './securityStrings'
import { SSO_TEST_MESSAGE_TYPE, outcomeFromSearch, ssoOutcomeKey } from './ssoTest'

/**
 * T-038-01 (F-ENT-001, D10): the page the test sign-in popup lands on (/org/sso-test?outcome=...). It posts the outcome to the
 * settings page that opened it, with this window's own origin as the target, then closes. Without an opener (or if closing is
 * refused) it shows the outcome as friendly text. It needs no session: it only relays a query value and never shows a raw code.
 */
export default function SsoTestResultPage(): ReactElement {
  const outcome = outcomeFromSearch(window.location.search)
  const [relayed, setRelayed] = useState(false)

  useEffect(() => {
    const opener = window.opener as Window | null
    if (outcome === null || opener === null || opener === undefined || opener.closed) return
    try {
      opener.postMessage({ type: SSO_TEST_MESSAGE_TYPE, outcome }, window.location.origin)
      setRelayed(true)
      window.close()
    } catch {
      // The opener is on another origin or gone: the text below stays on screen.
    }
  }, [outcome])

  return (
    <div className="cc">
      <div className="cc-card og-unavailable">
        <p className="og-members-note" role="status" data-testid="sso-test-result">
          {outcome === null ? i18n.t('org.security.resultNone') : i18n.t(ssoOutcomeKey(outcome))}
        </p>
        {!relayed && outcome !== null && <p className="og-members-note">{i18n.t('org.security.resultClose')}</p>}
      </div>
    </div>
  )
}
