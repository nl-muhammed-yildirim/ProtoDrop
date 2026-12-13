import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import CollectionRequest from './CollectionRequest'
import { contributorFields } from './fieldSetup'
import type { ContributorFieldKey, FieldSetup } from './fieldSetup'

const FIELD_LABELS: Record<ContributorFieldKey, string> = {
  name: 'collect.guest.nameLabel',
  email: 'collect.guest.emailLabel',
  files: 'collect.guest.filesLabel',
}

interface CollectionPreviewProps {
  collectorName: string | null
  title: string
  description: string | null
  dueAt: string | null
  fieldSetup: FieldSetup
}

/** US-068-01 (AC-068-1.1): what contributors will see, from the normalized values that Create stores. Not a live region: it changes on every keystroke. */
export default function CollectionPreview({ collectorName, title, description, dueAt, fieldSetup }: CollectionPreviewProps): ReactElement {
  return (
    <section className="cc-preview" aria-labelledby="cc-preview-heading">
      <h2 id="cc-preview-heading" className="cc-preview-heading">{i18n.t('collect.preview.heading')}</h2>
      <div className="cc-preview-sheet">
        <CollectionRequest collectorName={collectorName} title={title} description={description} dueAt={dueAt}
          titleAs="h3" titlePlaceholder={i18n.t('collect.preview.titlePlaceholder')} />
        <ul className="cc-preview-fields">
          {contributorFields(fieldSetup).map(({ key, required }) => (
            <li key={key}>
              <span>{i18n.t(FIELD_LABELS[key])}</span>{' '}
              <span className="cp-field-mode">{i18n.t(required ? 'collect.guest.required' : 'collect.guest.optional')}</span>
            </li>
          ))}
        </ul>
      </div>
      <p className="cc-helper">{i18n.t('collect.preview.hint')}</p>
    </section>
  )
}
