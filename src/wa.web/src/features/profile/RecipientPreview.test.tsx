// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { describe, expect, it } from 'vitest'

import RecipientPreview from './RecipientPreview'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function mount(props: { name: string; fallbackName: string; orgName: string | null; logoUrl: string | null; branded: boolean }) {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(RecipientPreview, props)) })
  return { host, unmount: () => { root.unmount(); host.remove() } }
}

const BRANDED = { name: 'Elif Demir', fallbackName: 'elif', orgName: 'Demir Photography', logoUrl: 'https://blob.test/l.png' }

describe('RecipientPreview (US-067-02)', () => {
  it('shows logo, org line and headline when branded (AC-067-2.2)', () => {
    const { host, unmount } = mount({ ...BRANDED, branded: true })
    expect(host.querySelector('img.pf-preview-logo')?.getAttribute('src')).toBe('https://blob.test/l.png')
    expect(host.querySelector('.pf-preview-org')?.textContent).toBe('Demir Photography')
    expect(host.querySelector('.pf-preview-headline')?.textContent).toBe('Elif Demir sent you 3 files')
    unmount()
  })

  it('drops logo and org line when not branded (AC-067-2.3)', () => {
    const { host, unmount } = mount({ ...BRANDED, branded: false })
    expect(host.querySelector('img')).toBeNull()
    expect(host.querySelector('.pf-preview-org')).toBeNull()
    expect(host.querySelector('.pf-preview-headline')?.textContent).toBe('Elif Demir sent you 3 files')
    unmount()
  })

  it('falls back to the email local part for a blank name', () => {
    const { host, unmount } = mount({ ...BRANDED, name: '   ', fallbackName: 'ada', branded: false })
    expect(host.querySelector('.pf-preview-headline')?.textContent).toBe('ada sent you 3 files')
    unmount()
  })
})
