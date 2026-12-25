import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import './auditStrings'

/** US-032-03 (FR-032-4): the one canonical audit statement — a quiet footnote, not a banner. Same key on the sign page and the tracking view. */
export default function AuditStatement(): ReactElement {
  return <p className="doc-audit-note">{i18n.t('documents.audit.gdpr')}</p>
}
