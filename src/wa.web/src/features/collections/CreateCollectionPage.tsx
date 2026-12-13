import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import { formatDate } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'
import { loadFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'
import { PLAN_PATH } from '../billing/planRoute'
import ErrorScreen from '../errors/ErrorScreen'
import { FILES_PATH } from '../files/filesRoute'
import CollectLinkField from './CollectLinkField'
import CollectionPreview from './CollectionPreview'
import { COLLECTION_DESCRIPTION_MAX, COLLECTION_TITLE_MAX, normalizeDescription, normalizeTitle } from './collectionText'
import { collectUrl, createCollection, fetchCollectPlan } from './createCollection'
import type { CreatedCollection } from './createCollection'
import { collectionDashboardPath } from './collectionsRoute'
import { dueDateToIso, graceEndsAtIso, hasPassed } from './dueDate'
import { DEFAULT_FIELD_SETUP } from './fieldSetup'
import type { FieldSetup } from './fieldSetup'

type Phase = 'checking' | 'absent' | 'gated' | 'form' | 'created'
type FieldName = 'title' | 'description'

/** US-025-03: the three field-setup switches, in render order. */
const SETUP_SWITCHES: { key: keyof FieldSetup; id: string; labelKey: string }[] = [
  { key: 'requireName', id: 'cc-require-name', labelKey: 'collect.fields.requireName' },
  { key: 'requireEmail', id: 'cc-require-email', labelKey: 'collect.fields.requireEmail' },
  { key: 'requireFiles', id: 'cc-require-files', labelKey: 'collect.fields.requireFiles' },
]

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-025-01 (F-COL-001, AC-025-4): the "New collection" screen at /collections/new.
 * Phases: checking (gate + entitlement read) -> absent (feature.collect off: SPA not-found), gated (Free: "Collect requires Pro."
 * with a plan link, shown before the user types), form, created (title + link to send). A POST 403 lands on the same gate panel.
 * US-068-01: the form has a live preview beside it (what contributors see, with the server's public collector name); after creating,
 * Copy link is the first and only primary action (AC-068-1.3).
 */
export default function CreateCollectionPage(): ReactElement | null {
  const [phase, setPhase] = useState<Phase>('checking')
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [dueDate, setDueDate] = useState('')
  const [fieldSetup, setFieldSetup] = useState<FieldSetup>(DEFAULT_FIELD_SETUP)
  const [fieldError, setFieldError] = useState<{ field: FieldName; message: string } | null>(null)
  const [formError, setFormError] = useState<string | null>(null)
  const [pending, setPending] = useState(false)
  const [created, setCreated] = useState<CreatedCollection | null>(null)
  const [collectorName, setCollectorName] = useState<string | null>(null)
  const pendingRef = useRef(false) // double-submit guard that holds even before React re-renders

  useEffect(() => {
    let cancelled = false
    void (async () => {
      const [, plan] = await Promise.all([loadFeatureGates(), fetchCollectPlan()])
      if (cancelled) return
      setCollectorName(plan.collectorName)
      if (!useFeatureGateStore.getState()['feature.collect']) setPhase('absent')
      else if (plan.entitled === false) setPhase('gated')
      else setPhase('form')
    })()
    return () => { cancelled = true }
  }, [])

  function clearFieldError(field: FieldName): void {
    setFieldError((current) => (current?.field === field ? null : current))
  }

  async function onSubmit(e: FormEvent): Promise<void> {
    e.preventDefault()
    if (pendingRef.current) return
    setFieldError(null)
    setFormError(null)

    const normalizedTitle = normalizeTitle(title)
    if (normalizedTitle.length === 0) {
      setFieldError({ field: 'title', message: i18n.t('collect.create.titleRequired') })
      return
    }

    pendingRef.current = true
    setPending(true)
    const outcome = await createCollection(normalizedTitle, normalizeDescription(description), fieldSetup, dueDateToIso(dueDate))
    pendingRef.current = false
    setPending(false)

    if (outcome.kind === 'created') {
      setCreated(outcome.collection)
      setPhase('created')
    } else if (outcome.kind === 'proRequired') {
      setPhase('gated')
    } else if (outcome.kind === 'invalid' && outcome.field === 'title') {
      setFieldError({ field: 'title', message: i18n.t('collect.create.titleTooLong', { max: COLLECTION_TITLE_MAX }) })
    } else if (outcome.kind === 'invalid' && outcome.field === 'description') {
      setFieldError({ field: 'description', message: i18n.t('collect.create.descriptionTooLong', { max: COLLECTION_DESCRIPTION_MAX }) })
    } else {
      setFormError(i18n.t('collect.create.failed'))
    }
  }

  if (phase === 'checking') return null

  if (phase === 'absent') {
    return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  }

  if (phase === 'gated') {
    return (
      <div className="cc">
        <div className="cc-card">
          <h1 className="cc-heading">{i18n.t('collect.create.heading')}</h1>
          <p className="cc-gate">{i18n.t('collect.gate.proRequired')}</p>
          <a className="pf-plan-link" href={PLAN_PATH}>{i18n.t('collect.gate.seePlans')}</a>
        </div>
      </div>
    )
  }

  if (phase === 'created' && created) {
    return (
      <div className="cc">
        <div className="cc-card">
          <h1 className="cc-heading">{i18n.t('collect.created.heading')}</h1>
          <p className="cc-created-title">{created.title}</p>
          <span className="pf-label">{i18n.t('collect.created.linkLabel')}</span>
          <CollectLinkField url={collectUrl(created.linkId)} autoFocus />
          <button type="button" className="btn-secondary" onClick={() => navigate(collectionDashboardPath(created.id))}>{i18n.t('collect.created.viewSubmissions')}</button>
          <button type="button" className="btn-quiet" onClick={() => navigate(FILES_PATH)}>{i18n.t('collect.created.backToFiles')}</button>
        </div>
      </div>
    )
  }

  const titleError = fieldError?.field === 'title' ? fieldError.message : null
  const descriptionError = fieldError?.field === 'description' ? fieldError.message : null

  const dueAt = dueDateToIso(dueDate)
  const graceEndsAt = dueAt === null ? null : graceEndsAtIso(dueAt)
  let dueHelper = i18n.t('collect.create.dueHelper')
  if (graceEndsAt !== null) {
    dueHelper = hasPassed(graceEndsAt)
      ? i18n.t('collect.create.dueOver')
      : i18n.t('collect.create.dueLate', { date: formatDate(graceEndsAt, { month: 'long' }) })
  }

  return (
    <div className="cc cc-split">
      <form className="cc-form" onSubmit={(e) => { void onSubmit(e) }} noValidate>
        <div>
          <h1 className="cc-heading">{i18n.t('collect.create.heading')}</h1>
          <p className="cc-intro">{i18n.t('collect.create.intro')}</p>
        </div>

        <div>
          <label className="pf-label" htmlFor="cc-title">{i18n.t('collect.create.titleLabel')}</label>
          <input id="cc-title" className="cc-input" type="text" value={title} maxLength={COLLECTION_TITLE_MAX}
            aria-invalid={titleError !== null} aria-describedby={titleError ? 'cc-title-error cc-title-count' : 'cc-title-count'}
            onChange={(e) => { setTitle(e.target.value); clearFieldError('title') }} />
          <p id="cc-title-count" className="cc-helper">{i18n.t('link.ready.noteCounter', { used: title.length, max: COLLECTION_TITLE_MAX })}</p>
          {titleError && <p id="cc-title-error" className="pf-error" role="alert">{titleError}</p>}
        </div>

        <div>
          <label className="pf-label" htmlFor="cc-description">{i18n.t('collect.create.descriptionLabel')}</label>
          <textarea id="cc-description" className="cc-input cc-textarea" value={description} maxLength={COLLECTION_DESCRIPTION_MAX}
            aria-invalid={descriptionError !== null} aria-describedby={descriptionError ? 'cc-description-error cc-description-count' : 'cc-description-count'}
            onChange={(e) => { setDescription(e.target.value); clearFieldError('description') }} />
          <p id="cc-description-count" className="cc-helper">{i18n.t('link.ready.noteCounter', { used: description.length, max: COLLECTION_DESCRIPTION_MAX })}</p>
          {descriptionError && <p id="cc-description-error" className="pf-error" role="alert">{descriptionError}</p>}
        </div>

        <div>
          <label className="pf-label" htmlFor="cc-due">{i18n.t('collect.create.dueLabel')}</label>
          <input id="cc-due" className="cc-input" type="date" value={dueDate} aria-describedby="cc-due-helper"
            onChange={(e) => setDueDate(e.target.value)} />
          <p id="cc-due-helper" className="cc-helper">{dueHelper}</p>
        </div>

        <fieldset className="cc-fields">
          <legend className="pf-label">{i18n.t('collect.fields.legend')}</legend>
          {SETUP_SWITCHES.map(({ key, id, labelKey }) => (
            <label key={key} className="cc-check" htmlFor={id}>
              <input id={id} className="cc-check-input" type="checkbox" role="switch" checked={fieldSetup[key]}
                onChange={(e) => setFieldSetup((s) => ({ ...s, [key]: e.target.checked }))} />
              <span>{i18n.t(labelKey)}</span>
            </label>
          ))}
          <p className="cc-helper">{i18n.t('collect.fields.helper')}</p>
        </fieldset>

        {formError && <p className="pf-error" role="alert">{formError}</p>}

        <button type="submit" className="mf-new-btn" disabled={pending}>{i18n.t('collect.create.submit')}</button>
      </form>
      <CollectionPreview collectorName={collectorName} title={normalizeTitle(title)} description={normalizeDescription(description)}
        dueAt={dueAt} fieldSetup={fieldSetup} />
    </div>
  )
}
