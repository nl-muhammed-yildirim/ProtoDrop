import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { afterEach, describe, expect, it, vi } from 'vitest'

import { DOCUMENT_TITLE_MAX, fetchSignPlan, loadDocumentTracking } from './documents'

const DOCUMENT_CS = fileURLToPath(new URL('../../../../wa.domain/Document.cs', import.meta.url))

afterEach(() => { vi.unstubAllGlobals() })

const stub = (res: () => Response): void => { vi.stubGlobal('fetch', async () => res()) }

describe('documents client (US-030-01)', () => {
  it('title cap mirrors Document.TitleMaxLength (drift guard)', () => {
    const max = Number(readFileSync(DOCUMENT_CS, 'utf8').match(/TitleMaxLength = (\d+)/)?.[1])
    expect(DOCUMENT_TITLE_MAX).toBe(max)
  })

  it('fetchSignPlan reads features.sign and the size limits', async () => {
    stub(() => new Response(JSON.stringify({ features: { sign: true }, limits: { maxTransferSize: 10, maxSingleFile: 5 } }), { status: 200 }))
    expect(await fetchSignPlan()).toEqual({ entitled: true, limits: { maxTransferSize: 10, maxSingleFile: 5, retentionDays: 0 } })
  })

  it('fetchSignPlan: a missing sign flag is Free; a failed read is unknown', async () => {
    stub(() => new Response(JSON.stringify({ features: {} }), { status: 200 }))
    expect((await fetchSignPlan()).entitled).toBe(false)
    stub(() => new Response('', { status: 500 }))
    expect(await fetchSignPlan()).toEqual({ entitled: null, limits: null })
  })

  it('loadDocumentTracking maps found, 404 and failure', async () => {
    const doc = { id: 'i', linkId: 'abcd2345', title: 'T', status: 'sending', createdAt: 'x', signers: [] }
    stub(() => new Response(JSON.stringify(doc), { status: 200 }))
    expect(await loadDocumentTracking('abcd2345')).toEqual({ kind: 'found', document: doc })
    stub(() => new Response('{}', { status: 404 }))
    expect(await loadDocumentTracking('abcd2345')).toEqual({ kind: 'notFound' })
    stub(() => new Response('{}', { status: 500 }))
    expect(await loadDocumentTracking('abcd2345')).toEqual({ kind: 'error' })
  })
})
