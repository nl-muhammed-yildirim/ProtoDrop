import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import FinalDocumentButton from './FinalDocumentButton'
import { partyFinalDocumentUrl } from './finalDocument'
import './finalStrings'

/**
 * US-033-02 (FR-033-3, AC-033-2, D-40): a party's personal page from the final_ready email. No session — the token in the URL is the permission.
 * Every click on the button makes a fresh 30-minute download link; the page works until the document is deleted.
 */
export default function FinalPartyPage({ linkId, token }: { linkId: string; token: string }): ReactElement {
  const heading = i18n.t('documents.final.partyHeading')
  return (
    <section className="es" aria-label={heading}>
      <div className="es-card">
        <h1 className="es-heading">{heading}</h1>
        <p className="es-sub">{i18n.t('documents.final.partyNote')}</p>
        <FinalDocumentButton documentId={linkId} endpoint={partyFinalDocumentUrl(linkId, token)} />
        <p className="es-ref">{i18n.t('error.ref.label')} {linkId}</p>
      </div>
    </section>
  )
}
