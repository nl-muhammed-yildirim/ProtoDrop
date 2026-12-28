import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import i18n from '../../core/i18n/init'
import { getTraceParent } from '../../core/traceparent'
import { PLAN_PATH } from '../billing/planRoute'
import { ORG_NAME_MAX, ORG_SLUG_MAX, createOrganization, isValidSlug, normalizeSlug, slugFromName } from './orgApi'
import { readOrgEligibility } from './orgEligibility'
import { rememberOrg } from './orgMemory'
import { orgSettingsPath } from './orgRoute'

type Phase = 'checking' | 'notBusiness' | 'member' | 'form'
type FieldName = 'name' | 'slug'

interface CreateOrgPageProps {
  userId: string
  onNavigate: (path: string) => void
}

/**
 * T-040-01-02 (F-ENT-003, FR-040-1, AC-040-1): the "Set up your organization" screen at /org/new.
 * Phases: checking (GET /auth/me) -> notBusiness (copy + plan link) | member (already in an organization) | form. A failed
 * read also shows the form, so the server decides. Region is text, not a control (D-41). On 409 the server's suggestions
 * are offered as buttons (EC-040-5); one Idempotency-Key per page mount covers every retry (TA-4.1.5).
 */
export default function CreateOrgPage({ userId, onNavigate }: CreateOrgPageProps): ReactElement | null {
  const [phase, setPhase] = useState<Phase>('checking')
  const [name, setName] = useState('')
  const [slug, setSlug] = useState('')
  const [slugEdited, setSlugEdited] = useState(false)
  const [fieldError, setFieldError] = useState<{ field: FieldName; message: string } | null>(null)
  const [formError, setFormError] = useState<string | null>(null)
  const [suggestions, setSuggestions] = useState<string[]>([])
  const [pending, setPending] = useState(false)
  const pendingRef = useRef(false) // double-submit guard that holds even before React re-renders
  const keyRef = useRef<string | null>(null)
  const slugRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    const ac = new AbortController()
    void (async () => {
      try {
        const res = await fetch(`${API_BASE}/auth/me`, { credentials: 'include', headers: { traceparent: getTraceParent() }, signal: ac.signal })
        const eligibility = res.ok ? readOrgEligibility(await res.json().catch(() => null), userId) : 'unknown'
        if (ac.signal.aborted) return
        setPhase(eligibility === 'notBusiness' ? 'notBusiness' : eligibility === 'member' ? 'member' : 'form')
      } catch {
        if (!ac.signal.aborted) setPhase('form')
      }
    })()
    return () => ac.abort()
  }, [userId])

  function onNameChange(value: string): void {
    setName(value)
    if (!slugEdited) setSlug(slugFromName(value))
    setFieldError((c) => (c?.field === 'name' ? null : c))
  }

  function onSlugChange(value: string): void {
    setSlug(value)
    setSlugEdited(true)
    setSuggestions([])
    setFieldError((c) => (c?.field === 'slug' ? null : c))
  }

  function pickSuggestion(value: string): void {
    onSlugChange(value)
    slugRef.current?.focus()
  }

  async function onSubmit(e: FormEvent): Promise<void> {
    e.preventDefault()
    if (pendingRef.current) return
    setFieldError(null)
    setFormError(null)

    const trimmed = name.trim()
    if (trimmed.length === 0) {
      setFieldError({ field: 'name', message: i18n.t('org.create.nameRequired') })
      return
    }
    const normalized = normalizeSlug(slug)
    if (!isValidSlug(normalized)) {
      setFieldError({ field: 'slug', message: i18n.t('org.create.slugInvalid') })
      return
    }

    keyRef.current ??= crypto.randomUUID()
    pendingRef.current = true
    setPending(true)
    const outcome = await createOrganization(trimmed, normalized, keyRef.current)
    pendingRef.current = false
    setPending(false)

    if (outcome.kind === 'created') {
      rememberOrg(userId, outcome.org)
      onNavigate(orgSettingsPath(outcome.org.id))
    } else if (outcome.kind === 'slugTaken') {
      setSuggestions(outcome.suggestions)
      setFieldError({ field: 'slug', message: i18n.t('org.create.slugTaken') })
    } else if (outcome.kind === 'invalid' && outcome.field === 'name') {
      setFieldError({ field: 'name', message: i18n.t('org.create.nameTooLong', { max: ORG_NAME_MAX }) })
    } else if (outcome.kind === 'invalid' && outcome.field === 'slug') {
      setFieldError({ field: 'slug', message: i18n.t('org.create.slugInvalid') })
    } else if (outcome.kind === 'forbidden') {
      setFormError(i18n.t('org.create.forbidden'))
    } else {
      setFormError(i18n.t('org.create.failed'))
    }
  }

  if (phase === 'checking') return null

  if (phase === 'notBusiness' || phase === 'member') {
    return (
      <div className="cc">
        <div className="cc-card">
          <h1 className="cc-heading">{i18n.t('org.create.heading')}</h1>
          <p className="cc-gate">{i18n.t(phase === 'member' ? 'org.create.alreadyMember' : 'org.create.notBusiness')}</p>
          {phase === 'notBusiness' && <a className="pf-plan-link" href={PLAN_PATH}>{i18n.t('org.create.seePlans')}</a>}
        </div>
      </div>
    )
  }

  const nameError = fieldError?.field === 'name' ? fieldError.message : null
  const slugError = fieldError?.field === 'slug' ? fieldError.message : null

  return (
    <div className="cc">
      <form className="cc-form" onSubmit={(e) => { void onSubmit(e) }} noValidate>
        <h1 className="cc-heading">{i18n.t('org.create.heading')}</h1>

        <div>
          <label className="pf-label" htmlFor="og-name">{i18n.t('org.create.nameLabel')}</label>
          <input id="og-name" className="cc-input" type="text" value={name} maxLength={ORG_NAME_MAX}
            aria-invalid={nameError !== null} aria-describedby={nameError ? 'og-name-error' : undefined}
            onChange={(e) => onNameChange(e.target.value)} />
          {nameError && <p id="og-name-error" className="pf-error" role="alert">{nameError}</p>}
        </div>

        <div>
          <label className="pf-label" htmlFor="og-slug">{i18n.t('org.create.slugLabel')}</label>
          <input id="og-slug" ref={slugRef} className="cc-input" type="text" value={slug} maxLength={ORG_SLUG_MAX}
            autoCapitalize="none" autoCorrect="off" spellCheck={false}
            aria-invalid={slugError !== null} aria-describedby={slugError ? 'og-slug-error og-slug-helper' : 'og-slug-helper'}
            onChange={(e) => onSlugChange(e.target.value)} />
          <p id="og-slug-helper" className="cc-helper">{i18n.t('org.create.slugHelper')}</p>
          {slugError && <p id="og-slug-error" className="pf-error" role="alert">{slugError}</p>}
          {suggestions.length > 0 && (
            <ul className="og-suggestions">
              {suggestions.map((s) => (
                <li key={s}><button type="button" className="btn-secondary" onClick={() => pickSuggestion(s)}>{s}</button></li>
              ))}
            </ul>
          )}
        </div>

        <div>
          <span className="pf-label">{i18n.t('org.create.regionLabel')}</span>
          <p className="og-region">{i18n.t('org.region.westeurope')}</p>
          <p className="cc-helper">{i18n.t('org.create.regionNote')}</p>
        </div>

        {formError && <p className="pf-error" role="alert">{formError}</p>}

        <button type="submit" className="mf-new-btn" disabled={pending}>{i18n.t('org.create.submit')}</button>
      </form>
    </div>
  )
}
