import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { loadFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'
import { formatBytes } from '../../core/upload/formatBytes'
import { PLAN_PATH } from '../billing/planRoute'
import CollectLinkField from '../collections/CollectLinkField'
import ErrorScreen from '../errors/ErrorScreen'
import { FILES_PATH } from '../files/filesRoute'
import { ALBUM_TITLE_MAX, normalizeTitle } from './albumText'
import { albumUrl, createAlbum, fetchAlbumsPlan } from './albums'
import type { CreatedAlbum } from './albums'

type Phase = 'checking' | 'absent' | 'gated' | 'form' | 'created'
type FieldName = 'title' | 'maxSize'

const BYTES_PER_GB = 1024 * 1024 * 1024

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/** The GB field as bytes: '' -> null (plan quota), a positive number -> whole bytes, anything else -> NaN (invalid). */
function parseMaxSizeBytes(gb: string): number | null {
  const text = gb.trim()
  if (text.length === 0) return null
  const value = Number(text)
  if (!Number.isFinite(value) || value <= 0) return Number.NaN
  return Math.floor(value * BYTES_PER_GB)
}

/**
 * US-034-01 (F-ALB-001): the "New album" screen at /albums/new.
 * Phases: checking (gate + entitlement read) -> absent (feature.albums off: SPA not-found), gated (Free: "Albums require Pro."
 * with a plan link), form (title, optional password, optional size cap), created (title + link to share).
 * A POST 403 lands on the same gate panel. Reuses the Collect card styling (.cc-*).
 */
export default function CreateAlbumPage(): ReactElement | null {
  const [phase, setPhase] = useState<Phase>('checking')
  const [title, setTitle] = useState('')
  const [password, setPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [maxSizeGb, setMaxSizeGb] = useState('')
  const [allowedBytes, setAllowedBytes] = useState<number | null>(null)
  const [fieldError, setFieldError] = useState<{ field: FieldName; message: string } | null>(null)
  const [formError, setFormError] = useState<string | null>(null)
  const [pending, setPending] = useState(false)
  const [created, setCreated] = useState<CreatedAlbum | null>(null)
  const pendingRef = useRef(false) // double-submit guard that holds even before React re-renders

  useEffect(() => {
    let cancelled = false
    void (async () => {
      const [, plan] = await Promise.all([loadFeatureGates(), fetchAlbumsPlan()])
      if (cancelled) return
      setAllowedBytes(plan.allowedBytes)
      if (!useFeatureGateStore.getState()['feature.albums']) setPhase('absent')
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
      setFieldError({ field: 'title', message: i18n.t('albums.create.titleRequired') })
      return
    }
    const maxSizeBytes = parseMaxSizeBytes(maxSizeGb)
    if (maxSizeBytes !== null && Number.isNaN(maxSizeBytes)) {
      setFieldError({ field: 'maxSize', message: i18n.t('albums.create.maxSizeInvalid') })
      return
    }
    if (maxSizeBytes !== null && allowedBytes !== null && maxSizeBytes > allowedBytes) {
      setFieldError({ field: 'maxSize', message: i18n.t('albums.create.maxSizeTooLarge', { quota: formatBytes(allowedBytes) }) })
      return
    }

    pendingRef.current = true
    setPending(true)
    const outcome = await createAlbum(normalizedTitle, password.length > 0 ? password : null, maxSizeBytes)
    pendingRef.current = false
    setPending(false)

    if (outcome.kind === 'created') {
      setCreated(outcome.album)
      setPhase('created')
    } else if (outcome.kind === 'proRequired') {
      setPhase('gated')
    } else if (outcome.kind === 'invalid' && outcome.field === 'title') {
      setFieldError({ field: 'title', message: i18n.t('albums.create.titleTooLong', { max: ALBUM_TITLE_MAX }) })
    } else if (outcome.kind === 'invalid' && outcome.field === 'maxSizeBytes') {
      setFieldError({
        field: 'maxSize',
        message: allowedBytes !== null
          ? i18n.t('albums.create.maxSizeTooLarge', { quota: formatBytes(allowedBytes) })
          : i18n.t('albums.create.maxSizeRejected'),
      })
    } else {
      setFormError(i18n.t('albums.create.failed'))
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
          <h1 className="cc-heading">{i18n.t('albums.create.heading')}</h1>
          <p className="cc-gate">{i18n.t('albums.gate.proRequired')}</p>
          <a className="pf-plan-link" href={PLAN_PATH}>{i18n.t('albums.gate.seePlans')}</a>
        </div>
      </div>
    )
  }

  if (phase === 'created' && created) {
    return (
      <div className="cc">
        <div className="cc-card">
          <h1 className="cc-heading">{i18n.t('albums.created.heading')}</h1>
          <p className="cc-created-title">{created.title}</p>
          <span className="pf-label">{i18n.t('albums.created.linkLabel')}</span>
          <CollectLinkField url={albumUrl(created.linkId)} autoFocus />
          <button type="button" className="btn-quiet" onClick={() => navigate(FILES_PATH)}>{i18n.t('albums.created.backToFiles')}</button>
        </div>
      </div>
    )
  }

  const titleError = fieldError?.field === 'title' ? fieldError.message : null
  const sizeError = fieldError?.field === 'maxSize' ? fieldError.message : null
  const sizeHint = allowedBytes !== null ? i18n.t('albums.create.maxSizeHint', { quota: formatBytes(allowedBytes) }) : null

  return (
    <div className="cc">
      <form className="cc-form" onSubmit={(e) => { void onSubmit(e) }} noValidate>
        <div>
          <h1 className="cc-heading">{i18n.t('albums.create.heading')}</h1>
        </div>

        <div>
          <label className="pf-label" htmlFor="ca-title">{i18n.t('albums.create.titleLabel')}</label>
          <input id="ca-title" className="cc-input" type="text" value={title} maxLength={ALBUM_TITLE_MAX}
            aria-invalid={titleError !== null} aria-describedby={titleError ? 'ca-title-error ca-title-count' : 'ca-title-count'}
            onChange={(e) => { setTitle(e.target.value); clearFieldError('title') }} />
          <p id="ca-title-count" className="cc-helper">{i18n.t('link.ready.noteCounter', { used: title.length, max: ALBUM_TITLE_MAX })}</p>
          {titleError && <p id="ca-title-error" className="pf-error" role="alert">{titleError}</p>}
        </div>

        <div className="ls-password-field">
          <label className="pf-label" htmlFor="ca-password">{i18n.t('albums.create.passwordLabel')}</label>
          <div className="ls-password-row">
            <input id="ca-password" className="ls-password-input" type={showPassword ? 'text' : 'password'} value={password}
              autoComplete="new-password" onChange={(e) => setPassword(e.target.value)} />
            <button type="button" className="ls-password-toggle btn-secondary" aria-pressed={showPassword}
              aria-label={showPassword ? i18n.t('link.ready.hidePasswordAria') : i18n.t('link.ready.showPasswordAria')}
              onClick={() => setShowPassword((s) => !s)}>
              {showPassword ? i18n.t('link.ready.hideButton') : i18n.t('link.ready.showButton')}
            </button>
          </div>
        </div>

        <div>
          <label className="pf-label" htmlFor="ca-max-size">{i18n.t('albums.create.maxSizeLabel')}</label>
          <input id="ca-max-size" className="cc-input" type="number" inputMode="decimal" min="0" step="any" value={maxSizeGb}
            aria-invalid={sizeError !== null} aria-describedby={sizeError ? 'ca-max-size-error ca-max-size-hint' : 'ca-max-size-hint'}
            onChange={(e) => { setMaxSizeGb(e.target.value); clearFieldError('maxSize') }} />
          {sizeHint && <p id="ca-max-size-hint" className="cc-helper">{sizeHint}</p>}
          {sizeError && <p id="ca-max-size-error" className="pf-error" role="alert">{sizeError}</p>}
        </div>

        {formError && <p className="pf-error" role="alert">{formError}</p>}

        <button type="submit" className="mf-new-btn" disabled={pending}>{i18n.t('albums.create.submit')}</button>
      </form>
    </div>
  )
}
