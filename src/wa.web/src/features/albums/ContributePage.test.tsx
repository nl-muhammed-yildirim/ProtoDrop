// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import ContributePage from './ContributePage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const realStart = useUploadEngine.getState().start

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })
const state = (over: Record<string, unknown> = {}): Response =>
  json(200, { albumId: 'al1', title: 'Summer', status: 'active', contributorName: 'Ann', limits: { maxTransferSize: 100, maxSingleFile: 100 }, ...over })

async function render(): Promise<{ host: HTMLElement; cleanup: () => void }> {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  await act(async () => { root.render(createElement(ContributePage, { linkId: 'abcd2345', token: 't'.repeat(64) })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

afterEach(() => {
  vi.unstubAllGlobals()
  useUploadEngine.setState({ start: realStart })
  useUploadEngine.getState().reset()
})

describe('ContributePage (US-036-01)', () => {
  it('shows the form with the stored name prefilled (FR-036-5)', async () => {
    vi.stubGlobal('fetch', async () => state())
    const { host, cleanup } = await render()
    expect(host.querySelector('h1')!.textContent).toBe('Add files to Summer')
    expect((host.querySelector('#al-name') as HTMLInputElement).value).toBe('Ann')
    expect(host.querySelector('button.cp-submit')).not.toBeNull()
    cleanup()
  })

  it('closed album: the state line, no form (AC-036-4)', async () => {
    vi.stubGlobal('fetch', async () => state({ status: 'closed' }))
    const { host, cleanup } = await render()
    expect(host.textContent).toContain('This album is closed.')
    expect(host.querySelector('form')).toBeNull()
    cleanup()
  })

  it.each([
    [410, 'Your contributor link has been updated — ask for a new one.'],
    [404, 'Oops — this page moved.'],
    [500, 'Something went wrong'],
  ])('a %i read -> "%s" (EC-036-4)', async (status, text) => {
    vi.stubGlobal('fetch', async () => json(status, {}))
    const { host, cleanup } = await render()
    expect(host.textContent).toContain(text)
    expect(host.querySelector('form')).toBeNull()
    cleanup()
  })

  it('after a send the count is announced and the name stays', async () => {
    vi.stubGlobal('fetch', async (input: RequestInfo | URL) => {
      const url = String(input)
      if (url.includes('/public/albums/')) return state({ contributorName: null })
      if (url.endsWith('/draft')) return json(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'f1', uploadUrl: 'https://blob.example/f1' }] })
      return json(201, { items: [{ id: 'i1' }] })
    })
    const { host, cleanup } = await render()
    const input = host.querySelector('#al-name') as HTMLInputElement
    const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => { set.call(input, 'Bo'); input.dispatchEvent(new Event('input', { bubbles: true })) })
    useUploadEngine.setState({ start: async () => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) })) } })
    act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }]) })
    await act(async () => { (host.querySelector('button.cp-submit') as HTMLButtonElement).click() })
    for (let i = 0; i < 10; i++) await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
    expect(host.querySelector('.al-added')!.textContent).toBe('1 file added')
    expect((host.querySelector('#al-name') as HTMLInputElement).value).toBe('Bo')
    cleanup()
  })
})
