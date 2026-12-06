// @vitest-environment jsdom
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import i18n, { SUPPORTED_LOCALES } from '../../core/i18n/init'
import SiteFooter from './SiteFooter'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const KEY = 'protoDrop.accountLocale'

let host: HTMLElement
let root: Root | null = null

function installStorage(entries: Record<string, string> = {}, throwOnSet = false): Map<string, string> {
  const store = new Map<string, string>(Object.entries(entries))
  Object.defineProperty(window, 'localStorage', {
    configurable: true,
    value: {
      getItem: (k: string) => (store.has(k) ? store.get(k)! : null),
      setItem: (k: string, v: string) => {
        if (throwOnSet) throw new Error('blocked')
        store.set(k, String(v))
      },
      removeItem: (k: string) => { store.delete(k) },
    },
  })
  return store
}

function setNavigatorLanguage(language: string): void {
  Object.defineProperty(window.navigator, 'language', { configurable: true, value: language })
}

function mount(): void {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root!.render(<SiteFooter />) })
}

function unmount(): void {
  if (root) act(() => root!.unmount())
  root = null
  host?.remove()
}

function pick(code: string): void {
  const select = host.querySelector('select') as HTMLSelectElement
  act(() => {
    select.value = code
    select.dispatchEvent(new Event('change', { bubbles: true }))
  })
}

async function importInitFresh() {
  vi.resetModules()
  return await import('../../core/i18n/init')
}

beforeEach(() => { installStorage(); setNavigatorLanguage('en-US') })

afterEach(async () => {
  unmount()
  await i18n.changeLanguage('en')
  vi.restoreAllMocks()
})

describe('SiteFooter (US-062-05)', () => {
  it('AC-062-5.1: labelled picker lists all 8 languages by endonym', () => {
    mount()
    const footer = host.querySelector('footer.sf')!
    const select = footer.querySelector('select') as HTMLSelectElement
    const label = footer.querySelector('label') as HTMLLabelElement
    expect(label.htmlFor).toBe(select.id)
    expect(label.textContent).toBe(i18n.t('profile.language.label'))
    const options = [...select.options]
    expect(options.map((o) => o.value)).toEqual(SUPPORTED_LOCALES)
    expect(SUPPORTED_LOCALES).toHaveLength(8)
    for (const o of options) {
      expect(o.lang).toBe(o.value)
      expect(o.textContent).toBe(i18n.t(`profile.language.${o.value}`))
    }
    expect(select.value).toBe(i18n.language)
  })

  it('EC-062-5.1 / AC-062-5.3: no links and no placeholder or privacy/terms text in any locale', async () => {
    for (const code of SUPPORTED_LOCALES) {
      await i18n.changeLanguage(code)
      mount()
      const footer = host.querySelector('footer.sf')!
      expect(footer.querySelector('a')).toBeNull()
      const text = footer.textContent ?? ''
      expect(text).not.toMatch(/\[[A-Z][A-Z ]+\]/)
      expect(text.toLowerCase()).not.toContain('privacy')
      expect(text.toLowerCase()).not.toContain('terms')
      unmount()
    }
  })

  it('AC-062-5.2: the pick switches the UI, is stored and wins over the browser after a reload', async () => {
    const store = installStorage()
    setNavigatorLanguage('de-DE')
    mount()
    pick('nl')
    expect(i18n.language).toBe('nl')
    expect(store.get(KEY)).toBe('nl')
    expect((host.querySelector('select') as HTMLSelectElement).value).toBe('nl')
    const fresh = await importInitFresh()
    expect(fresh.default.language).toBe('nl')
  })

  it('EC-062-5.2: blocked storage still switches; a fresh load falls back to en', async () => {
    installStorage({}, true)
    setNavigatorLanguage('ja-JP')
    mount()
    expect(() => pick('fr')).not.toThrow()
    expect(i18n.language).toBe('fr')
    expect((host.querySelector('select') as HTMLSelectElement).value).toBe('fr')
    const fresh = await importInitFresh()
    expect(fresh.default.language).toBe('en')
  })

  it('EC-062-5.2: a corrupt stored value falls back to the browser language', async () => {
    installStorage({ [KEY]: 'xx' })
    setNavigatorLanguage('pt-BR')
    const fresh = await importInitFresh()
    expect(fresh.default.language).toBe('pt')
  })
})
