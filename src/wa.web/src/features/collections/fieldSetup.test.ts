import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

import { contributorFields, DEFAULT_FIELD_SETUP, readFieldSetup, validateContributor } from './fieldSetup'

// Parity with the server defaults (FR-025-1): reads wa.domain/Collection.cs, same idiom as collectionText.test.ts.
const COLLECTION_CS = readFileSync(new URL('../../../../wa.domain/Collection.cs', import.meta.url), 'utf8')
const csBool = (name: string): boolean => new RegExp(`${name} = (true|false);`).exec(COLLECTION_CS)?.[1] === 'true'

describe('fieldSetup (US-025-03)', () => {
  it('DEFAULT_FIELD_SETUP mirrors Collection.DefaultRequire*', () => {
    expect(/DefaultRequireName = (true|false);/.test(COLLECTION_CS)).toBe(true)
    expect(DEFAULT_FIELD_SETUP).toEqual({
      requireName: csBool('DefaultRequireName'),
      requireEmail: csBool('DefaultRequireEmail'),
      requireFiles: csBool('DefaultRequireFiles'),
    })
  })

  it.each([false, true].flatMap((n) => [false, true].flatMap((e) => [false, true].map((f) => [n, e, f] as const))))(
    'contributorFields(%s,%s,%s) lists name, email, files in order with each flag',
    (requireName, requireEmail, requireFiles) => {
      const fields = contributorFields({ requireName, requireEmail, requireFiles })
      expect(fields.map((x) => x.key)).toEqual(['name', 'email', 'files'])
      expect(fields.map((x) => x.required)).toEqual([requireName, requireEmail, requireFiles])
    },
  )

  it('readFieldSetup: missing -> defaults', () => {
    expect(readFieldSetup(undefined)).toEqual(DEFAULT_FIELD_SETUP)
    expect(readFieldSetup({})).toEqual(DEFAULT_FIELD_SETUP)
  })

  it('readFieldSetup: non-boolean members -> defaults', () => {
    expect(readFieldSetup({ requireName: 'yes', requireEmail: 1, requireFiles: null })).toEqual(DEFAULT_FIELD_SETUP)
  })

  it('readFieldSetup: booleans pass verbatim', () => {
    expect(readFieldSetup({ requireName: false, requireEmail: true, requireFiles: false })).toEqual({ requireName: false, requireEmail: true, requireFiles: false })
  })
})

describe('validateContributor (US-026-02)', () => {
  const both = { requireName: true, requireEmail: true, requireFiles: true }
  const none = { requireName: false, requireEmail: false, requireFiles: true }

  it('required blank name / email -> required', () => {
    expect(validateContributor(both, { name: '  ', email: '' })).toEqual({ name: 'required', email: 'required' })
  })

  it('optional blank fields -> no errors', () => {
    expect(validateContributor(none, { name: '', email: '  ' })).toEqual({})
  })

  it('a non-blank invalid email is invalid whether required or optional', () => {
    expect(validateContributor(both, { name: 'Bo', email: 'not-an-email' })).toEqual({ email: 'invalid' })
    expect(validateContributor(none, { name: '', email: 'bo@nodot' })).toEqual({ email: 'invalid' })
  })

  it('a padded, mixed-case valid email passes', () => {
    expect(validateContributor(both, { name: 'Bo', email: ' Bo@Example.COM ' })).toEqual({})
  })
})
