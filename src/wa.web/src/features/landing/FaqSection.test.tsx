// @vitest-environment jsdom
import { readFileSync, readdirSync } from 'node:fs'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { afterEach, describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import FaqSection from './FaqSection'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

let host: HTMLElement
let root: Root

function mount(el: React.ReactElement): void {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root.render(el) })
}

afterEach(() => {
  act(() => root.unmount())
  host.remove()
})

const ITEMS = ['account', 'recipient', 'link', 'retry'] as const
const FAQ_KEYS = [
  'landing.faq.title',
  ...ITEMS.flatMap((k) => [`landing.faq.${k}Q`, `landing.faq.${k}A`]),
]
const DIR = 'src/core/i18n/locales/'

function readLocales(): Record<string, Record<string, string>> {
  const files = readdirSync(DIR).filter((f) => f.endsWith('.json'))
  expect(files).toHaveLength(8)
  return Object.fromEntries(files.map((f) => [f, JSON.parse(readFileSync(DIR + f, 'utf8')) as Record<string, string>]))
}

describe('FaqSection (AC-062-5.1)', () => {
  it('renders a labelled h2 and four questions, each an h3 with an answer, and nothing focusable', () => {
    mount(<FaqSection />)
    const section = host.querySelector('section#lp-faq')
    expect(section).not.toBeNull()
    const label = document.getElementById(section!.getAttribute('aria-labelledby') ?? '')
    expect(label?.tagName).toBe('H2')
    expect(label?.textContent).toBe(i18n.t('landing.faq.title'))
    expect(host.querySelector('h1')).toBeNull()
    const lis = [...host.querySelectorAll('li')]
    expect(lis).toHaveLength(4)
    lis.forEach((li, i) => {
      expect(li.querySelectorAll('h3')).toHaveLength(1)
      expect(li.querySelector('h3')?.textContent).toBe(i18n.t(`landing.faq.${ITEMS[i]}Q`))
      expect(li.querySelector('p')?.textContent).toBe(i18n.t(`landing.faq.${ITEMS[i]}A`))
    })
    expect(host.querySelector('a,button,input,details,[tabindex]')).toBeNull()
  })
})

describe('FaqSection (EC-062-5.1)', () => {
  it('leaves the storage region question out: exactly four items, no region or storage wording', () => {
    const en = readLocales()['en.json']
    const keys = Object.keys(en).filter((k) => k.startsWith('landing.faq.'))
    expect(keys.sort()).toEqual([...FAQ_KEYS].sort())
    for (const k of keys) expect(en[k]).not.toMatch(/stored|region/i)
    mount(<FaqSection />)
    expect(host.querySelectorAll('li')).toHaveLength(4)
  })
})

describe('FaqSection copy in every language (AC-062-5.3)', () => {
  const locales = readLocales()

  it.each(Object.keys(locales))('%s: the nine faq keys are real text without digits or placeholders', (f) => {
    const dict = locales[f]
    const keys = Object.keys(dict).filter((k) => k.startsWith('landing.faq.'))
    expect(keys.sort()).toEqual([...FAQ_KEYS].sort())
    for (const k of keys) {
      const v = dict[k]
      expect(v.trim(), k).toBe(v)
      expect(v.length, k).toBeGreaterThan(0)
      expect(v, k).not.toBe(k)
      expect(v, k).not.toMatch(/\d/)
      expect(v, k).not.toContain('{{')
    }
  })

  it.each(Object.keys(locales))('%s: no placeholder text anywhere', (f) => {
    for (const [k, v] of Object.entries(locales[f])) {
      expect(v, k).not.toMatch(/\[[A-Z][A-Z ]+\]/)
      expect(v, k).not.toMatch(/\b(TODO|TBD|FIXME)\b/)
    }
  })
})
