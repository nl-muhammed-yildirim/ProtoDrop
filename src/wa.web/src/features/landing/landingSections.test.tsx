// @vitest-environment jsdom
import { readFileSync, readdirSync } from 'node:fs'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { afterEach, describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { formatBytes, formatBytesShort } from '../../core/upload/formatBytes'
import { getGuestLimits } from '../../core/upload/planLimits'
import type { GuestLimits } from '../../core/upload/planLimits'
import LifecycleSection from './LifecycleSection'
import RecipientPreviewSection from './RecipientPreviewSection'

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

describe('LifecycleSection (AC-062-2.1)', () => {
  it('shows the days, downloads and grace from the limits source', () => {
    mount(<LifecycleSection limits={getGuestLimits()} />)
    const h3 = [...host.querySelectorAll('h3')].map((h) => h.textContent ?? '')
    expect(h3[0]).toContain('7')
    expect(h3[1]).toContain('7')
    expect(h3[2]).toContain('10')
    expect(host.textContent).toContain('100')
    expect(host.textContent).toContain(formatBytesShort(getGuestLimits().maxZipSize))
    expect(host.querySelectorAll('.day-strip-cell')).toHaveLength(10)
    expect(host.querySelectorAll('.day-strip-cell.is-grace')).toHaveLength(3)
    expect(host.querySelectorAll('.day-strip-cell.is-last')).toHaveLength(1)
  })

  it('follows the values it is given', () => {
    const custom: GuestLimits = { ...getGuestLimits(), retentionDays: 30, graceDays: 5 }
    mount(<LifecycleSection limits={custom} />)
    const h3 = [...host.querySelectorAll('h3')].map((h) => h.textContent ?? '')
    expect(h3[0]).toContain('30')
    expect(h3[2]).toContain('35')
    expect(host.querySelectorAll('.day-strip-cell')).toHaveLength(35)
    expect(host.textContent).toContain('5 days')
  })

  it('no locale hardcodes a number and the placeholders survive', () => {
    const dir = 'src/core/i18n/locales/'
    const files = readdirSync(dir).filter((f) => f.endsWith('.json'))
    expect(files).toHaveLength(8)
    const needs: Record<string, string[]> = {
      'landing.lifecycle.liveTitle': ['{{days}}'],
      'landing.lifecycle.liveBody': ['{{downloads}}', '{{zip}}'],
      'landing.lifecycle.closeTitle': ['{{day}}'],
      'landing.lifecycle.deleteTitle': ['{{day}}'],
      'landing.lifecycle.deleteBody': ['{{grace}}'],
    }
    for (const f of files) {
      const data = JSON.parse(readFileSync(dir + f, 'utf8')) as Record<string, string>
      const keys = Object.keys(data).filter((k) => k.startsWith('landing.lifecycle.') || k.startsWith('landing.preview.'))
      expect(keys, f).toHaveLength(16)
      for (const k of keys) expect(data[k], `${f} ${k}`).not.toMatch(/\d/)
      for (const [k, tokens] of Object.entries(needs)) for (const tok of tokens) expect(data[k], `${f} ${k}`).toContain(tok)
    }
  })
})

describe('RecipientPreviewSection (AC-062-2.2)', () => {
  it('is a static example with sample rows and the downloads left', () => {
    mount(<RecipientPreviewSection limits={getGuestLimits()} />)
    const sheet = host.querySelector('figure.lp-sheet')
    expect(sheet?.getAttribute('aria-label')).toBeTruthy()
    expect(sheet?.textContent).toContain(i18n.t('landing.preview.sampleSender'))
    const rows = sheet!.querySelectorAll('.lp-files li')
    expect(rows).toHaveLength(3)
    expect(rows[0].querySelector('.lp-size')?.textContent).toBe(formatBytes(1932735283))
    expect(sheet?.textContent).toContain(i18n.t('recipient.active.downloadsLeft', { count: 100 }))
    expect(host.querySelector('img,button,a,input')).toBeNull()
  })
})

describe('account-only abilities (AC-062-2.3)', () => {
  it('are separate sentences that name the account', () => {
    mount(<><LifecycleSection limits={getGuestLimits()} /><RecipientPreviewSection limits={getGuestLimits()} /></>)
    const acc = [...host.querySelectorAll('.lp-account')].map((e) => e.textContent)
    expect(acc).toEqual([i18n.t('landing.lifecycle.closeAccount'), i18n.t('landing.lifecycle.deleteAccount')])
    for (const a of acc) expect(a).toContain('with an account')
    const others = [...host.querySelectorAll('p,h2,h3,li')].filter((e) => !e.classList.contains('lp-account') && !e.classList.contains('lp-lead'))
    for (const e of others) expect(e.textContent?.toLowerCase(), e.textContent ?? '').not.toContain('account')
  })
})
