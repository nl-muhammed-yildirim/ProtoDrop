import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { loadFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'
import { formatBytes } from '../../core/upload/formatBytes'
import { checkLimits, limitMessage } from '../../core/upload/planLimits'
import type { PlanLimits } from '../../core/upload/planLimits'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import { PLAN_PATH } from '../billing/planRoute'
import CollectLinkField from '../collections/CollectLinkField'
import { normalizeTitle } from '../collections/collectionText'
import ErrorScreen from '../errors/ErrorScreen'
import { FILES_PATH } from '../files/filesRoute'
import DropZone from '../landing/DropZone'
import StagingRows from '../landing/StagingRows'
import { useFolderDrop } from '../landing/folderDrop'
import { DOCUMENT_TITLE_MAX, fetchSignPlan, resetPendingDocument, sendDocument } from './documents'
import type { CreatedDocument } from './documents'
import { documentTrackingUrl } from './documentsRoute'

type Phase = 'checking' | 'absent' | 'gated' | 'form' | 'sent'
type FieldName = 'title' | 'file' | 'signers'

/** One signer row. The key is stable so reordering keeps each input's focus and value with its row. */
interface SignerRow { key: number; email: string }

const EMAIL_SHAPE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-030-01 (F-SGN-001): the "Send a document for signature" screen at /documents/new.
 * Phases: checking (gate + entitlement read) -> absent (feature.sign off: SPA not-found), gated (Free: "Sign requires Pro."
 * with a plan link), form (one PDF, a title, signers in order), sent (the tracking link). Signers sign one after another, so the
 * order is part of the form. A create 403 lands on the same gate panel. Reuses the Collect card styling (.cc-*).
 */
export default function CreateDocumentPage(): ReactElement | null {
  const [phase, setPhase] = useState<Phase>('checking')
  const [limits, setLimits] = useState<PlanLimits | null>(null)
  const [title, setTitle] = useState('')
  const [titleTouched, setTitleTouched] = useState(false)
  const [signers, setSigners] = useState<SignerRow[]>([{ key: 0, email: '' }])
  const [fieldError, setFieldError] = useState<{ field: FieldName; message: string } | null>(null)
  const [formError, setFormError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [sent, setSent] = useState<CreatedDocument | null>(null)
  const sendingRef = useRef(false) // double-submit guard that holds even before React re-renders
  const nextKey = useRef(1)
  const files = useUploadEngine((s) => s.files)
  const overall = useUploadEngine((s) => s.overall)
  const reading = useFolderDrop((s) => s.reading > 0)

  useEffect(() => {
    useUploadEngine.getState().reset()
    resetPendingDocument()
    return () => { useUploadEngine.getState().reset(); resetPendingDocument() }
  }, [])

  useEffect(() => {
    let cancelled = false
    void (async () => {
      const [, plan] = await Promise.all([loadFeatureGates(), fetchSignPlan()])
      if (cancelled) return
      setLimits(plan.limits)
      if (!useFeatureGateStore.getState()['feature.sign']) setPhase('absent')
      else if (plan.entitled === false) setPhase('gated')
      else setPhase('form')
    })()
    return () => { cancelled = true }
  }, [])

  // The title starts as the file name without ".pdf" until the sender types their own.
  const firstName = files.length === 1 ? files[0].name : null
  useEffect(() => {
    if (titleTouched || firstName === null) return
    setTitle(normalizeTitle(firstName.replace(/\.pdf$/i, '')).slice(0, DOCUMENT_TITLE_MAX))
  }, [firstName, titleTouched])

  function clearFieldError(field: FieldName): void {
    setFieldError((current) => (current?.field === field ? null : current))
  }

  function setEmail(key: number, email: string): void {
    setSigners((rows) => rows.map((r) => (r.key === key ? { ...r, email } : r)))
    clearFieldError('signers')
  }

  function move(index: number, by: -1 | 1): void {
    setSigners((rows) => {
      const to = index + by
      if (to < 0 || to >= rows.length) return rows
      const next = rows.slice()
      ;[next[index], next[to]] = [next[to], next[index]]
      return next
    })
  }

  function removeSigner(key: number): void {
    setSigners((rows) => (rows.length > 1 ? rows.filter((r) => r.key !== key) : rows))
  }

  const check = limits ? checkLimits(files, limits) : { overFileIds: new Set<string>() }
  const limitText = limits ? limitMessage(files, checkLimits(files, limits), limits) : null

  async function onSubmit(e: FormEvent): Promise<void> {
    e.preventDefault()
    if (sendingRef.current || limitText !== null || useFolderDrop.getState().reading > 0) return
    setFieldError(null)
    setFormError(null)

    if (files.length !== 1) {
      setFieldError({ field: 'file', message: i18n.t('documents.create.onePdf') })
      return
    }
    if (!/\.pdf$/i.test(files[0].name)) {
      setFieldError({ field: 'file', message: i18n.t('documents.create.notPdf') })
      return
    }
    const normalizedTitle = normalizeTitle(title)
    if (normalizedTitle.length === 0) {
      setFieldError({ field: 'title', message: i18n.t('documents.create.titleRequired') })
      return
    }
    const emails = signers.map((r) => r.email.trim())
    if (emails.some((m) => !EMAIL_SHAPE.test(m))) {
      setFieldError({ field: 'signers', message: i18n.t('documents.create.signerInvalid') })
      return
    }

    sendingRef.current = true
    setSending(true)
    const outcome = await sendDocument({ title: normalizedTitle, signers: emails })
    sendingRef.current = false
    setSending(false)

    if (outcome.kind === 'created') {
      useUploadEngine.getState().reset()
      setSent(outcome.document)
      setPhase('sent')
    } else if (outcome.kind === 'proRequired') {
      setPhase('gated')
    } else if (outcome.kind === 'invalid' && outcome.field !== null) {
      const message = outcome.field === 'title'
        ? i18n.t('documents.create.titleTooLong', { max: DOCUMENT_TITLE_MAX })
        : outcome.field === 'file' ? i18n.t('documents.create.notPdf') : (outcome.message ?? i18n.t('documents.create.signerInvalid'))
      setFieldError({ field: outcome.field, message })
    } else if (outcome.kind === 'tooLarge') {
      setFormError(outcome.details ?? i18n.t('documents.create.failed'))
    } else if (outcome.kind !== 'uploadIncomplete') {
      setFormError(i18n.t('documents.create.failed')) // an incomplete upload shows its failed rows with Retry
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
          <h1 className="cc-heading">{i18n.t('documents.create.heading')}</h1>
          <p className="cc-gate">{i18n.t('documents.gate.proRequired')}</p>
          <a className="pf-plan-link" href={PLAN_PATH}>{i18n.t('documents.gate.seePlans')}</a>
        </div>
      </div>
    )
  }

  if (phase === 'sent' && sent) {
    return (
      <div className="cc">
        <div className="cc-card">
          <h1 className="cc-heading">{i18n.t('documents.sent.heading')}</h1>
          <p className="cc-created-title">{sent.title}</p>
          <p className="cc-helper">{i18n.t('documents.sent.firstEmailed')}</p>
          <span className="pf-label">{i18n.t('documents.sent.linkLabel')}</span>
          <CollectLinkField url={documentTrackingUrl(sent.linkId)} autoFocus />
          <button type="button" className="btn-quiet" onClick={() => navigate(FILES_PATH)}>{i18n.t('documents.sent.backToFiles')}</button>
        </div>
      </div>
    )
  }

  const titleError = fieldError?.field === 'title' ? fieldError.message : null
  const fileError = fieldError?.field === 'file' ? fieldError.message : null
  const signersError = fieldError?.field === 'signers' ? fieldError.message : null

  return (
    <div className="cc">
      <form className="cc-form" onSubmit={(e) => { void onSubmit(e) }} noValidate>
        <div>
          <h1 className="cc-heading">{i18n.t('documents.create.heading')}</h1>
        </div>

        <div>
          <DropZone titleAs="h2" title={i18n.t('documents.create.dropTitle')} />
          {files.length > 0 && (
            <>
              <StagingRows files={files} overFileIds={check.overFileIds} />
              <p className="sl-total">{i18n.t('landing.staging.totalSingle', { total: formatBytes(overall.totalBytes) })}</p>
            </>
          )}
          {limitText && <p className="sl-limit-msg" role="alert">{limitText}</p>}
          {fileError && <p className="pf-error" role="alert">{fileError}</p>}
        </div>

        <div>
          <label className="pf-label" htmlFor="cd-title">{i18n.t('documents.create.titleLabel')}</label>
          <input id="cd-title" className="cc-input" type="text" value={title} maxLength={DOCUMENT_TITLE_MAX}
            aria-invalid={titleError !== null} aria-describedby={titleError ? 'cd-title-error' : undefined}
            onChange={(e) => { setTitle(e.target.value); setTitleTouched(true); clearFieldError('title') }} />
          {titleError && <p id="cd-title-error" className="pf-error" role="alert">{titleError}</p>}
        </div>

        <fieldset className="cd-signers">
          <legend className="pf-label">{i18n.t('documents.create.signersLabel')}</legend>
          <p className="cc-helper">{i18n.t('documents.create.signersHelper')}</p>
          {signers.map((row, i) => (
            <div key={row.key} className="cd-signer">
              <label className="pf-label" htmlFor={`cd-signer-${row.key}`}>{i18n.t('documents.create.signerLabel', { position: i + 1 })}</label>
              <input id={`cd-signer-${row.key}`} className="cc-input" type="email" autoComplete="off" value={row.email}
                aria-invalid={signersError !== null} onChange={(e) => setEmail(row.key, e.target.value)} />
              <button type="button" className="btn-quiet" disabled={i === 0} aria-label={i18n.t('documents.create.moveUp', { position: i + 1 })} onClick={() => move(i, -1)}>{'\u2191'}</button>
              <button type="button" className="btn-quiet" disabled={i === signers.length - 1} aria-label={i18n.t('documents.create.moveDown', { position: i + 1 })} onClick={() => move(i, 1)}>{'\u2193'}</button>
              <button type="button" className="btn-quiet" disabled={signers.length === 1} aria-label={i18n.t('documents.create.remove', { position: i + 1 })} onClick={() => removeSigner(row.key)}>{'\u00d7'}</button>
            </div>
          ))}
          {signersError && <p className="pf-error" role="alert">{signersError}</p>}
          <button type="button" className="btn-secondary cd-add" onClick={() => setSigners((rows) => [...rows, { key: nextKey.current++, email: '' }])}>
            {i18n.t('documents.create.addSigner')}
          </button>
        </fieldset>

        {formError && <p className="pf-error" role="alert">{formError}</p>}

        <button type="submit" className="btn-primary" disabled={sending || reading || limitText !== null}>
          {sending ? i18n.t('documents.create.sending') : i18n.t('documents.create.send')}
        </button>
      </form>
    </div>
  )
}
