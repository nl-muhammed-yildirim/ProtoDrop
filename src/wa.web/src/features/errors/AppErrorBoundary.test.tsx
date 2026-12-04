// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { DocumentTitle } from '../../core/i18n/useDocumentTitle'
import AppErrorBoundary from './AppErrorBoundary'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function Page(props: { fail: boolean }) {
  if (props.fail) throw new Error('boom')
  return createElement(DocumentTitle, { titleKey: 'app.title.files' })
}

afterEach(() => { vi.restoreAllMocks() })

describe('AppErrorBoundary title (EC-060-3.2)', () => {
  it('a caught render error gets its own title', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { root.render(createElement(AppErrorBoundary, null, createElement(Page, { fail: false }))) })
    expect(document.title).toBe('My files - ProtoDrop')
    act(() => { root.render(createElement(AppErrorBoundary, null, createElement(Page, { fail: true }))) })
    expect(document.title).toBe('Something went wrong - ProtoDrop')
    act(() => { root.unmount() })
    host.remove()
  })
})
