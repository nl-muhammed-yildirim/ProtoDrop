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

/** The contributor page's fields in render order; every field is shown, `required` decides the mark (US-026-02). */
export function contributorFields(setup: FieldSetup): ContributorField[] {
  return [
    { key: 'name', required: setup.requireName },
    { key: 'email', required: setup.requireEmail },
    { key: 'files', required: setup.requireFiles },
  ]
}
