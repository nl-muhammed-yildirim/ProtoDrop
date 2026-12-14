import { validateAddress } from '../sender/recipients'

/** US-025-03 (FR-025-1): the collector's per-field setup; DEFAULT_FIELD_SETUP mirrors Collection.Default* (parity test). */
export interface FieldSetup { requireName: boolean; requireEmail: boolean; requireFiles: boolean }

export const DEFAULT_FIELD_SETUP: Readonly<FieldSetup> = { requireName: true, requireEmail: false, requireFiles: true }

export type ContributorFieldKey = 'name' | 'email' | 'files'

export interface ContributorField { key: ContributorFieldKey; required: boolean }

/** Wire -> setup; a missing or non-boolean member takes its default. */
export function readFieldSetup(dto: { requireName?: unknown; requireEmail?: unknown; requireFiles?: unknown } | null | undefined): FieldSetup {
  const pick = (v: unknown, d: boolean): boolean => (typeof v === 'boolean' ? v : d)
  return {
    requireName: pick(dto?.requireName, DEFAULT_FIELD_SETUP.requireName),
    requireEmail: pick(dto?.requireEmail, DEFAULT_FIELD_SETUP.requireEmail),
    requireFiles: pick(dto?.requireFiles, DEFAULT_FIELD_SETUP.requireFiles),
  }
}

/** The contributor page's fields in render order, files first (AC-068-4.1); every field is shown, `required` decides the mark (US-026-02). */
export function contributorFields(setup: FieldSetup): ContributorField[] {
  return [
    { key: 'files', required: setup.requireFiles },
    { key: 'name', required: setup.requireName },
    { key: 'email', required: setup.requireEmail },
  ]
}

export type ContributorFieldError = 'required' | 'invalid'

export interface ContributorErrors { name?: ContributorFieldError; email?: ContributorFieldError }

/**
 * US-026-02 (FR-026-1, EC-026-5): the pre-flight check of the typed name and email against the collection's setup, so a form that the
 * server would refuse never uploads. A required blank value is 'required'; any non-blank email must look like an address ('invalid'),
 * required or not. The server's MailAddress rule stays the real one.
 */
export function validateContributor(setup: FieldSetup, values: { name: string; email: string }): ContributorErrors {
  const errors: ContributorErrors = {}
  if (setup.requireName && values.name.trim() === '') errors.name = 'required'
  const email = values.email.trim().toLowerCase()
  if (email === '') {
    if (setup.requireEmail) errors.email = 'required'
  } else if (!validateAddress(email)) {
    errors.email = 'invalid'
  }
  return errors
}
