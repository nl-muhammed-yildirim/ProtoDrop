// @vitest-environment jsdom
/** T-068-02-01: CollectionTimeline (AC-068-2.2): opened, due and close dates plus decorative day cells. */
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'

import { formatDate } from '../../core/i18n/format'
import { setupI18nForTests } from '../../core/i18n/testSetup'
import CollectionTimeline from './CollectionTimeline'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const CREATED = '2026-11-28T10:00:00Z'
const DUE = '2026-12-04T12:00:00Z'
const GRACE = '2026-12-11T12:00:00Z'

const roots: Array<ReturnType<typeof createRoot>> = []

type Props = { status?: 'open' | 'pastDue' | 'closed'; graceEndsAt?: string; closedAt?: string | null }

function renderStrip(now: string, props: Props = {}): HTMLDivElement {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(now))
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  roots.push(root)
  act(() => {
    root.render(createElement(CollectionTimeline, {
      status: props.status ?? 'open', createdAt: CREATED, dueAt: DUE, graceEndsAt: props.graceEndsAt ?? GRACE, closedAt: props.closedAt ?? null,
    }))
  })
  return host
}

const count = (host: HTMLElement, cls: string): number => host.querySelectorAll(`.day-strip-cell.${cls}`).length
const texts = (host: HTMLElement): string[] => Array.from(host.querySelectorAll('.cd-dates li')).map((li) => li.textContent ?? '')
const day = (iso: string): string => formatDate(iso, { month: 'long' })

beforeAll(async () => {
  await setupI18nForTests()
})

afterEach(() => {
  act(() => {
    for (const r of roots.splice(0)) r.unmount()
  })
  document.body.innerHTML = ''
  vi.useRealTimers()
})

describe('CollectionTimeline (AC-068-2.2)', () => {
  it('AC-068-2.2: open shows opened, due and close', () => {
    const host = renderStrip('2026-12-01T09:00:00Z')
    expect(texts(host)).toEqual([`Opened ${day(CREATED)}`, `Due ${day(DUE)}`, `Closes ${day(GRACE)}`])
    expect(host.querySelector('.day-strip-cells')?.getAttribute('aria-hidden')).toBe('true')
    expect(count(host, 'is-last')).toBe(1)
    expect(count(host, 'is-grace')).toBe(7)
  })

  it('the close date is the server\'s grace end', () => {
    const late = '2026-12-13T12:00:00Z'
    const host = renderStrip('2026-12-01T09:00:00Z', { graceEndsAt: late })
    expect(texts(host)[2]).toBe(`Closes ${day(late)}`)
    expect(count(host, 'is-grace')).toBe(9)
  })

  it('past due: no last cell, the grace days run down, the third text still says Closes', () => {
    const host = renderStrip('2026-12-06T09:00:00Z', { status: 'pastDue' })
    expect(count(host, 'is-last')).toBe(0)
    expect(count(host, 'is-grace')).toBe(5)
    expect(texts(host)[2]).toBe(`Closes ${day(GRACE)}`)
  })

  it.each(['2026-12-09T08:00:00Z', '2026-12-13T08:00:00Z'])('closed early or late (%s) shows closedAt', (closedAt) => {
    const host = renderStrip('2026-12-14T09:00:00Z', { status: 'closed', closedAt })
    expect(texts(host)[2]).toBe(`Closed ${day(closedAt)}`)
    expect(host.textContent).not.toContain('Closes')
    const cells = host.querySelectorAll('.day-strip-cell')
    expect(cells.length).toBeGreaterThan(0)
    expect(Array.from(cells).every((c) => c.classList.contains('is-past'))).toBe(true)
  })

  it('closed without a date: the third text is just Closed', () => {
    const host = renderStrip('2026-12-14T09:00:00Z', { status: 'closed', closedAt: null })
    expect(texts(host)[2]).toBe('Closed')
  })

  it('moves on at midnight: one more past cell after a day', () => {
    const host = renderStrip('2026-12-01T09:00:00Z')
    const before = count(host, 'is-past')
    act(() => { vi.advanceTimersByTime(24 * 3_600_000) })
    expect(count(host, 'is-past')).toBe(before + 1)
  })
})
