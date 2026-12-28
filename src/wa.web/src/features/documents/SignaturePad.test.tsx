// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import SignaturePad from './SignaturePad'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function render(onSign: (m: string, b: Blob) => Promise<string | null>): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(SignaturePad, { onSign: onSign as never })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

const ctxStub = {
  beginPath: vi.fn(), moveTo: vi.fn(), lineTo: vi.fn(), stroke: vi.fn(), clearRect: vi.fn(), fillText: vi.fn(),
  strokeStyle: '', lineWidth: 0, lineCap: '', lineJoin: '', fillStyle: '', font: '', textBaseline: '',
}

/** jsdom has no 2d context: stub it (and toBlob) for the canvas cases. */
function stubCanvas(): void {
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(ctxStub as never)
  vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation((cb) => cb(new Blob(['png'], { type: 'image/png' })))
}

const button = (host: HTMLElement, name: string) => [...host.querySelectorAll('button')].find((b) => b.textContent === name) as HTMLButtonElement
const fire = (el: Element, type: string) => act(() => { el.dispatchEvent(new MouseEvent(type, { bubbles: true, clientX: 10, clientY: 10 })) })

afterEach(() => { vi.restoreAllMocks() })

describe('SignaturePad (US-031-01)', () => {
  it('draw: Sign is disabled until a stroke, then sends draw with a PNG; Clear disables it again (AC-031-1)', async () => {
    stubCanvas()
    const onSign = vi.fn(async () => null)
    const { host, cleanup } = render(onSign)
    const sign = button(host, 'Sign')
    expect(sign.disabled).toBe(true)

    const canvas = host.querySelector('canvas')!
    fire(canvas, 'pointerdown')
    fire(canvas, 'pointermove')
    fire(canvas, 'pointerup')
    expect(sign.disabled).toBe(false)

    await act(async () => { sign.click() })
    expect(onSign).toHaveBeenCalledTimes(1)
    const [method, blob] = onSign.mock.calls[0] as unknown as [string, Blob]
    expect(method).toBe('draw')
    expect(blob.type).toBe('image/png')

    await act(async () => { button(host, 'Clear').click() })
    expect(button(host, 'Sign').disabled).toBe(true)
    cleanup()
  })

  it('type: Enter in the field submits with type (EC-031-4, AC-031-2)', async () => {
    stubCanvas()
    const onSign = vi.fn(async () => null)
    const { host, cleanup } = render(onSign)
    await act(async () => { button(host, 'Type').click() })
    const input = host.querySelector('input[type="text"]') as HTMLInputElement
    expect(button(host, 'Sign').disabled).toBe(true)

    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
      setter.call(input, 'Jane Doe')
      input.dispatchEvent(new Event('input', { bubbles: true }))
    })
    await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })

    expect(onSign).toHaveBeenCalledTimes(1)
    expect((onSign.mock.calls[0] as unknown as [string])[0]).toBe('type')
    expect(ctxStub.fillText).toHaveBeenCalledWith('Jane Doe', expect.any(Number), expect.any(Number), expect.any(Number))
    cleanup()
  })

  it('upload: a 2 MB file shows the too-large error and does not sign (EC-031-3)', async () => {
    stubCanvas()
    const onSign = vi.fn(async () => null)
    const { host, cleanup } = render(onSign)
    await act(async () => { button(host, 'Upload').click() })
    const input = host.querySelector('input[type="file"]') as HTMLInputElement
    const big = new File([new Uint8Array(2 * 1024 * 1024)], 'sig.png', { type: 'image/png' })

    await act(async () => {
      Object.defineProperty(input, 'files', { value: [big], configurable: true })
      input.dispatchEvent(new Event('change', { bubbles: true }))
    })

    expect(host.querySelector('.field-error')!.textContent).toBe('This image is larger than 1 MB. Choose a smaller one.')
    expect(button(host, 'Sign').disabled).toBe(true)
    expect(onSign).not.toHaveBeenCalled()
    cleanup()
  })

  it('upload: a small PNG signs with upload', async () => {
    stubCanvas()
    const onSign = vi.fn(async () => null)
    const { host, cleanup } = render(onSign)
    await act(async () => { button(host, 'Upload').click() })
    const input = host.querySelector('input[type="file"]') as HTMLInputElement
    const small = new File([new Uint8Array(100)], 'sig.png', { type: 'image/png' })

    await act(async () => {
      Object.defineProperty(input, 'files', { value: [small], configurable: true })
      input.dispatchEvent(new Event('change', { bubbles: true }))
    })
    await act(async () => { button(host, 'Sign').click() })

    expect((onSign.mock.calls[0] as unknown as [string])[0]).toBe('upload')
    cleanup()
  })

  it('upload: the picker accepts only PNG and JPEG', async () => {
    stubCanvas()
    const { host, cleanup } = render(async () => null)
    await act(async () => { button(host, 'Upload').click() })
    const input = host.querySelector('input[type="file"]') as HTMLInputElement

    expect(input.getAttribute('accept')).toBe('image/png,image/jpeg')
    cleanup()
  })

  it('upload: a WebP file shows the wrong-type error and does not sign', async () => {
    stubCanvas()
    const onSign = vi.fn(async () => null)
    const { host, cleanup } = render(onSign)
    await act(async () => { button(host, 'Upload').click() })
    const input = host.querySelector('input[type="file"]') as HTMLInputElement
    const webp = new File([new Uint8Array(100)], 'sig.webp', { type: 'image/webp' })

    await act(async () => {
      Object.defineProperty(input, 'files', { value: [webp], configurable: true })
      input.dispatchEvent(new Event('change', { bubbles: true }))
    })

    expect(host.querySelector('[role="alert"]')?.textContent).toBe('Use a PNG or JPEG image.')
    expect(button(host, 'Sign').disabled).toBe(true)
    expect(onSign).not.toHaveBeenCalled()
    cleanup()
  })

  it('no canvas: only Upload is offered with a note (EC-031-2)', () => {
    const { host, cleanup } = render(async () => null)

    expect([...host.querySelectorAll('[role="tab"]')].map((t) => t.textContent)).toEqual(['Upload'])
    expect(host.textContent).toContain("Your browser can't draw here.")
    expect(host.querySelector('canvas')).toBeNull()
    cleanup()
  })

  it('shows the key returned by onSign inline and keeps the pad', async () => {
    stubCanvas()
    const { host, cleanup } = render(async () => 'documents.signPad.failed')
    const canvas = host.querySelector('canvas')!
    fire(canvas, 'pointerdown')

    await act(async () => { button(host, 'Sign').click() })

    expect(host.querySelector('.field-error')!.textContent).toBe("We couldn't save your signature. Try again.")
    expect(host.querySelector('canvas')).not.toBeNull()
    cleanup()
  })

  it('the drawing surface is a fixed light paper, not a theme token (dark theme keeps the ink visible)', () => {
    stubCanvas()
    const { host, cleanup } = render(async () => null)
    expect(host.querySelector('canvas')!.getAttribute('style')).not.toContain('var(--bg')
    expect(host.querySelector('canvas')!.style.background).toMatch(/^(#fff(fff)?|rgb\(255, 255, 255\))$/i)
    cleanup()
  })

  it('type: the name field has no invented length cap', async () => {
    stubCanvas()
    const { host, cleanup } = render(async () => null)
    await act(async () => { button(host, 'Type').click() })
    expect(host.querySelector('input[type="text"]')!.hasAttribute('maxlength')).toBe(false)
    cleanup()
  })

  it('tabs: ids link tab and panel; arrows, Home and End move selection and focus', async () => {
    stubCanvas()
    const { host, cleanup } = render(async () => null)
    const tabs = () => [...host.querySelectorAll<HTMLElement>('[role="tab"]')]
    const key = (k: string) => act(() => { host.querySelector('[role="tablist"]')!.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true })) })
    const selected = () => tabs().find((t) => t.getAttribute('aria-selected') === 'true')!.textContent

    const panel = host.querySelector('[role="tabpanel"]')!
    const tab = tabs()[0]
    expect(tab.getAttribute('aria-controls')).toBe(panel.id)
    expect(panel.getAttribute('aria-labelledby')).toBe(tab.id)
    expect(tabs().map((t) => t.tabIndex)).toEqual([0, -1, -1])

    key('ArrowRight')
    expect(selected()).toBe('Type')
    expect(document.activeElement?.id).toBe('sign-pad-tab-type')
    key('End')
    expect(selected()).toBe('Upload')
    key('ArrowRight')
    expect(selected()).toBe('Draw')
    key('ArrowLeft')
    expect(selected()).toBe('Upload')
    key('Home')
    expect(selected()).toBe('Draw')
    cleanup()
  })
})
