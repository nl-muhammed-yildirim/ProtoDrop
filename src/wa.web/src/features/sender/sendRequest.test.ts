// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { EMPTY_DETAILS, buildSendBody, postSend, resendMessage, sendKeyFor } from './sendRequest'
import type { Details, SendOutcome } from './sendRequest'

const stub = (status: number, body: unknown, raw = false): ReturnType<typeof vi.fn> => {
  const fn = vi.fn(async () => new Response(raw ? (body as string) : JSON.stringify(body), { status }))
  vi.stubGlobal('fetch', fn)
  return fn
}
afterEach(() => { vi.unstubAllGlobals() })

const typed: Details = { ...EMPTY_DETAILS, recipientsRaw: 'a@x.com, b@x.com', fromName: 'Ann', note: 'Hi', sendMode: 'schedule', scheduleLocal: '2027-01-01T10:00' }

describe('T-064-05-02 buildSendBody', () => {
  it('T-040-04-02: personal true is posted; absent or false has no personal key', () => {
    expect(JSON.parse(buildSendBody({ ...typed, personal: true }, 'email', null)).personal).toBe(true)
    expect('personal' in JSON.parse(buildSendBody(typed, 'email', null))).toBe(false)
    expect('personal' in JSON.parse(buildSendBody({ ...typed, personal: false }, 'email', null))).toBe(false)
  })

  it('link only posts emails [] with recipients typed, and no scheduledSendAt', () => {
    const body = JSON.parse(buildSendBody(typed, 'linkOnly', '2027-01-01T09:00:00.000Z')) as Record<string, unknown>
    expect(body.emails).toEqual([])
    expect('scheduledSendAt' in body).toBe(false)
    expect(body.senderName).toBe('Ann')
    expect(body.note).toBe('Hi')
  })

  it('email posts the typed recipients and the time', () => {
    const body = JSON.parse(buildSendBody(typed, 'email', '2027-01-01T09:00:00.000Z')) as Record<string, unknown>
    expect(body.emails).toEqual(['a@x.com', 'b@x.com'])
    expect(body.scheduledSendAt).toBe('2027-01-01T09:00:00.000Z')
  })

  it('omits blank sender fields and an empty password', () => {
    const body = JSON.parse(buildSendBody({ ...EMPTY_DETAILS, fromName: '  ', senderEmail: '', password: '' }, 'email', null)) as Record<string, unknown>
    expect(Object.keys(body)).toEqual(['emails'])
    expect(JSON.parse(buildSendBody({ ...EMPTY_DETAILS, password: 'pw' }, 'email', null)).password).toBe('pw')
  })
})

describe('T-064-05-02 sendKeyFor', () => {
  it('same body and transfer keep the key; a changed body or transfer makes a new one', () => {
    const k1 = sendKeyFor(null, 'b', 't')
    const prev = { key: k1, body: 'b', transferId: 't' }
    expect(sendKeyFor(prev, 'b', 't')).toBe(k1)
    expect(sendKeyFor(prev, 'b2', 't')).not.toBe(k1)
    expect(sendKeyFor(prev, 'b', 't2')).not.toBe(k1)
  })
})

describe('T-064-05-02 postSend', () => {
  it('posts to the transfer with the given key and body', async () => {
    const fn = stub(200, { expiresAt: '2027-01-08T00:00:00Z', recipients: ['a@x.com'], scheduledSendAt: null })
    const out = await postSend('t1', 'key-1', '{"emails":[]}')
    const [url, init] = fn.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(/\/transfers\/t1\/send$/)
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('key-1')
    expect(init.body).toBe('{"emails":[]}')
    expect(out.kind).toBe('sent')
    if (out.kind === 'sent') expect(out.info).toMatchObject({ recipientCount: 1, scheduledSendAt: null, expiresAt: '2027-01-08T00:00:00Z' })
  })

  const cases: Array<[string, number, unknown, SendOutcome['kind']]> = [
    ['S-24 409 active limit', 409, { code: 'ACTIVE_TRANSFERS_EXCEEDED', status: 409, details: 'x' }, 'activeLimit'],
    ['S-24 422 schedule window', 422, { code: 'SCHEDULE_OUT_OF_WINDOW', status: 422 }, 'scheduleWindow'],
    ['S-24 403', 403, { code: 'FORBIDDEN', status: 403 }, 'forbidden'],
    ['S-24 400', 400, { code: 'VALIDATION', status: 400 }, 'detailsRefused'],
    ['S-25 404', 404, { code: 'NOT_FOUND', status: 404 }, 'notAvailable'],
    ['S-25 422 size', 422, { code: 'TRANSFER_SIZE_EXCEEDED', status: 422 }, 'tooLarge'],
    ['S-25 410 FILES_GONE', 410, { code: 'FILES_GONE', status: 410 }, 'filesNotAccepted'],
    ['S-26 429', 429, { code: 'RATE_LIMITED', status: 429 }, 'rate'],
    ['S-26 4xx without a body', 403, '<html/>', 'rate'],
    ['S-27 500 with a Problem body', 500, { code: 'INTERNAL', status: 500 }, 'unknown'],
    ['S-27 502 without a body', 502, '<html/>', 'unknown'],
    ['S-27 408', 408, '', 'unknown'],
  ]
  it.each(cases)('%s', async (_t, status, body, kind) => {
    stub(status, body, typeof body === 'string')
    expect((await postSend('t', 'k', '{}')).kind).toBe(kind)
  })

  it('a lost request and an unreadable 2xx are unknown, and the cause is added when the answer names one', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('down') })
    expect(await postSend('t', 'k', '{}')).toEqual({ kind: 'unknown' })
    stub(200, 'garbage', true)
    expect(await postSend('t', 'k', '{}')).toEqual({ kind: 'unknown' })
    stub(500, { code: 'INTERNAL', status: 500, details: 'Something went wrong.' })
    expect(await postSend('t', 'k', '{}')).toEqual({ kind: 'unknown', details: 'Something went wrong.' })
    stub(500, { code: 'INTERNAL', status: 500 }) // the code is never shown: without a text there is nothing to add
    expect(await postSend('t', 'k', '{}')).toEqual({ kind: 'unknown', details: undefined })
    stub(409, { code: 'TRANSFER_NOT_DRAFT', status: 409, details: 'Already sent.' }) // m2: a 4xx carries its text too
    expect(await postSend('t', 'k', '{}')).toMatchObject({ kind: 'filesNotAccepted', details: 'Already sent.' })
  })
})

describe('T-064-05-02 resendMessage', () => {
  it('keeps today\'s texts: active limit, schedule window, and "failed" for all others incl. 410 FILES_GONE', () => {
    expect(resendMessage({ kind: 'activeLimit' })).toBe('activeLimit')
    expect(resendMessage({ kind: 'scheduleWindow' })).toBe('scheduleWindow')
    expect(resendMessage({ kind: 'filesNotAccepted' })).toBe('failed')
    expect(resendMessage({ kind: 'unknown' })).toBe('failed')
    expect(resendMessage({ kind: 'rate' })).toBe('failed')
  })
})
