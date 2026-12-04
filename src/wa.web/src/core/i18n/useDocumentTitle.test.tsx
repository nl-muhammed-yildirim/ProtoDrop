// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it } from 'vitest'

import i18n from './init'
import { DocumentTitle } from './useDocumentTitle'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

afterEach(async () => {
  await act(async () => { await i18n.changeLanguage('en') })
})

function mount(key: string): { root: ReturnType<typeof createRoot>; host: HTMLElement } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(DocumentTitle, { titleKey: key })) })
  return { root, host }
}

describe('DocumentTitle / useDocumentTitle', () => {
  it('writes "{page} - ProtoDrop" and follows a language switch without remount (EC-060-3.1)', async () => {
    const { root, host } = mount('app.title.files')
    expect(document.title).toBe('My files - ProtoDrop')
    await act(async () => { await i18n.changeLanguage('nl') })
    expect(document.title).toBe('Mijn bestanden - ProtoDrop')
    act(() => { root.unmount() })
    host.remove()
  })

  it('follows a key change (AC-060-3.2)', () => {
    const { root, host } = mount('app.title.files')
    act(() => { root.render(createElement(DocumentTitle, { titleKey: 'app.title.profile' })) })
    expect(document.title).toBe('Profile - ProtoDrop')
    act(() => { root.unmount() })
    host.remove()
  })

  it('stops listening after unmount', async () => {
    const { root, host } = mount('app.title.files')
    act(() => { root.unmount() })
    host.remove()
    document.title = 'x'
    await act(async () => { await i18n.changeLanguage('de') })
    expect(document.title).toBe('x')
  })
})
