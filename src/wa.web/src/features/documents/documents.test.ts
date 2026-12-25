import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { afterEach, describe, expect, it, vi } from 'vitest'

import { DOCUMENT_TITLE_MAX, MAX_DECLINE_REASON_LENGTH, declineDocument, fetchSignPlan, loadDocumentTracking } from './documents'

const RECIPIENT_CS = fileURLToPath(new URL('../../../../wa.domain/DocumentRecipient.cs', import.meta.url))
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

describe('declineDocument (US-031-03)', () => {
  it('reason cap mirrors DocumentRecipient.DeclineReasonMaxLength (drift guard)', () => {
    const max = Number(readFileSync(RECIPIENT_CS, 'utf8').match(/DeclineReasonMaxLength = (\d+)/)?.[1])
    expect(MAX_DECLINE_REASON_LENGTH).toBe(max)
  })

  it('POSTs the reason as JSON to the decline route and maps 200 to found', async () => {
    const signer = { state: 'declined', linkId: 'abcd2345', title: 'NDA', waitingFor: null, senderName: null, signedAt: null }
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(signer), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)
    expect(await declineDocument('abcd2345', 'tok', 'Wrong name')).toEqual({ kind: 'found', signer })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(/\/sign\/abcd2345\/sign\/tok\/decline$/)
    expect(init.method).toBe('POST')
    expect(init.body).toBe(JSON.stringify({ reason: 'Wrong name' }))
  })

  it('maps 404, 409, 400, other failures and network errors', async () => {
    const cases: [number, string][] = [[404, 'linkChanged'], [409, 'conflict'], [400, 'invalid'], [500, 'error']]
    for (const [status, kind] of cases) {
      stub(() => new Response('{}', { status }))
      expect((await declineDocument('abcd2345', 'tok', '')).kind, String(status)).toBe(kind)
    }
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect((await declineDocument('abcd2345', 'tok', '')).kind).toBe('error')
  })
})
