import { useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import ErrorScreen from '../errors/ErrorScreen'
import { fetchPublicCollection } from './publicCollection'
import type { PublicCollectionOutcome } from './publicCollection'

type Phase = { kind: 'loading' } | PublicCollectionOutcome

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-025-02 (F-COL-001, AC-025-2/3): the guest page at /collect/{linkId} — signed in or not. Read-only: "Files for {title}" plus the
 * description. An unknown link and a switched-off gate both show the SPA not-found screen. The per-field setup and the upload UX
 * extend this shell in US-025-03 / F-COL-002.
 */
export default function CollectPage({ linkId }: { linkId: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const sectionRef = useRef<HTMLElement>(null)

  useEffect(() => {
    let cancelled = false
    setPhase({ kind: 'loading' })
    void fetchPublicCollection(linkId).then((outcome) => {
      if (!cancelled) setPhase(outcome)
    })
    return () => { cancelled = true }
  }, [linkId, attempt])

  const found = phase.kind === 'found'
  useEffect(() => { // EC-016-3 precedent: focus lands on the page, never <body>.
    if (found) sectionRef.current?.focus()
  }, [found])

  if (phase.kind === 'loading') {
    return <p role="status">{i18n.t('collect.guest.loading')}</p>
  }
  if (phase.kind === 'notFound') {
    return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  }
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => setAttempt((n) => n + 1)} />
  }
  return (
    <section className="cp" ref={sectionRef} tabIndex={-1}>
      <div className="cp-card">
        <h1 className="cp-heading">{i18n.t('collect.guest.heading', { title: phase.title })}</h1>
        {phase.description && <p className="cp-description">{phase.description}</p>}
      </div>
    </section>
  )
}
