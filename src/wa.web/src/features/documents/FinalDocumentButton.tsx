import { useEffect, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { toastRole } from '../../core/ui/toastRole'
import { fetchFinalDocument, pollFinalDocument } from './finalDocument'
import './finalStrings'

type View = 'preparing' | 'ready' | 'expired' | 'error'

/**
 * US-033-01 (FR-033-1, AC-033-1/3, EC-033-3): the one button of a completed document. Preparing until final.pdf exists, then Download final;
 * every click asks for a fresh 30-minute URL (D-40). US-033-02: an optional endpoint points it at a party's personal link. A failed click shows an inline error and stays retryable; a failed background read does not.
 */
export default function FinalDocumentButton({ documentId, endpoint }: { documentId: string; endpoint?: string }): ReactElement {
  const [view, setView] = useState<View>('preparing')
  const [attempt, setAttempt] = useState(0)
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    void pollFinalDocument(documentId, { signal: controller.signal, endpoint }).then((out) => {
      if (out.kind === 'ready') setView('ready')
      else if (out.kind === 'expired') setView('expired')
      else if (out.kind === 'error') setView('error')
    })
    return () => controller.abort()
  }, [documentId, endpoint, attempt])

  async function download(): Promise<void> {
    setBusy(true)
    setFailed(false)
    const out = await fetchFinalDocument(documentId, undefined, endpoint)
    setBusy(false)
    if (out.kind === 'ready') window.location.assign(out.url)
    else if (out.kind === 'preparing') { setView('preparing'); setAttempt((n) => n + 1) }
    else if (out.kind === 'expired') setView('expired')
    else { setView('error'); setFailed(true) }
  }

  if (view === 'preparing') {
    return (
      <div>
        <button type="button" className="btn-primary" disabled aria-busy="true">
          <span className="cd-spinner" aria-hidden="true" />{i18n.t('documents.final.preparing')}
        </button>
        <p className="cc-helper">{i18n.t('documents.final.preparingNote')}</p>
      </div>
    )
  }
  if (view === 'expired') {
    return (
      <div>
        <button type="button" className="btn-primary" disabled>{i18n.t('documents.final.expired')}</button>
        <p className="cc-helper">{i18n.t('documents.final.expiredNote')}</p>
      </div>
    )
  }
  return (
    <div>
      <button type="button" className="btn-primary" disabled={busy} aria-busy={busy} onClick={() => { void download() }}>{i18n.t('documents.final.download')}</button>
      {failed && <p role={toastRole('error')} className="dz-toast">{i18n.t('documents.final.failed')}</p>}
    </div>
  )
}
