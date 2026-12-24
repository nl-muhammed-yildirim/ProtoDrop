// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { resetFeatureGates } from '../../core/features/featureGates'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import CreateDocumentPage from './CreateDocumentPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

interface Routes { gateOn?: boolean; sign?: boolean | 'fail' }

function stubFetch(routes: Routes): void {
  vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
    const url = typeof input === 'string' ? input : String(input)
    if (url.endsWith('/features')) return new Response(JSON.stringify({ 'feature.sign': routes.gateOn ?? true }), { status: 200 })
    if (url.endsWith('/billing/plan')) {
      if (routes.sign === 'fail') return new Response('', { status: 500 })
      return new Response(JSON.stringify({ features: { sign: routes.sign ?? true }, limits: { maxTransferSize: 1e9, maxSingleFile: 1e9 } }), { status: 200 })
    }
    return new Response('', { status: 404 })
  })
}

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(CreateDocumentPage)) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

function setValue(el: HTMLInputElement, value: string): void {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value)
  act(() => { el.dispatchEvent(new Event('input', { bubbles: true })) })
}

const stage = (name: string): void => {
  act(() => {
    useUploadEngine.getState().addFiles([{ name, size: 10, file: new File(['a'], name) }])
    useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
  })
}

async function submit(host: HTMLElement): Promise<void> {
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
  await flush()
}

const signerInputs = (host: HTMLElement): HTMLInputElement[] => [...host.querySelectorAll<HTMLInputElement>('.cd-signer input')]

afterEach(() => { useUploadEngine.getState().reset(); resetFeatureGates(); vi.unstubAllGlobals() })

describe('CreateDocumentPage (US-030-01)', () => {
  it('gate off renders the not-found screen', async () => {
    stubFetch({ gateOn: false })
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.es')).not.toBeNull()
    cleanup()
  })

  it('a Free plan shows the Pro panel with a plan link', async () => {
    stubFetch({ sign: false })
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.cc-gate')!.textContent).toBe('Sign requires Pro.')
    expect(host.querySelector('a.pf-plan-link')!.getAttribute('href')).toBe('/account/plan')
    cleanup()
  })

  it('a failed plan read still shows the form', async () => {
    stubFetch({ sign: 'fail' })
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('form')).not.toBeNull()
    cleanup()
  })

  it('prefills the title from the file name and keeps a typed title', async () => {
    stubFetch({})
    const { host, cleanup } = render()
    await flush()
    stage('Lease agreement.pdf')
    await flush()
    const title = host.querySelector<HTMLInputElement>('#cd-title')!
    expect(title.value).toBe('Lease agreement')
    setValue(title, 'My lease')
    expect(title.value).toBe('My lease')
    cleanup()
  })

  it('adds, reorders and removes signers', async () => {
    stubFetch({})
    const { host, cleanup } = render()
    await flush()
    act(() => { host.querySelector<HTMLButtonElement>('.cd-add')!.click() })
    setValue(signerInputs(host)[0], 'a@example.com')
    setValue(signerInputs(host)[1], 'b@example.com')
    act(() => { host.querySelector<HTMLButtonElement>('button[aria-label="Move signer 1 down"]')!.click() })
    expect(signerInputs(host).map((i) => i.value)).toEqual(['b@example.com', 'a@example.com'])
    act(() => { host.querySelector<HTMLButtonElement>('button[aria-label="Remove signer 1"]')!.click() })
    expect(signerInputs(host).map((i) => i.value)).toEqual(['a@example.com'])
    expect(host.querySelector<HTMLButtonElement>('button[aria-label="Remove signer 1"]')!.disabled).toBe(true)
    cleanup()
  })

  it('refuses a non-PDF, no file, and a bad signer address before any request', async () => {
    stubFetch({})
    const { host, cleanup } = render()
    await flush()
    await submit(host)
    expect(host.textContent).toContain('Add exactly one PDF file.')
    stage('photo.png')
    await submit(host)
    expect(host.textContent).toContain('Only PDF files can be sent for signature.')
    useUploadEngine.getState().reset()
    stage('a.pdf')
    await flush()
    setValue(signerInputs(host)[0], 'not-an-email')
    await submit(host)
    expect(host.textContent).toContain('Enter a full email address for every signer.')
    cleanup()
  })
})
