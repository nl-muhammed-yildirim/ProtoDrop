// @vitest-environment jsdom
/** T-061-04-02: DayStrip rendering, localized text, sizes and day-boundary re-render (US-061-04). */
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'

import { formatDate } from '../i18n/format'
import { setupI18nForTests } from '../i18n/testSetup'
import { DayStrip, type DayStripSize } from './DayStrip'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const TZ = 'Europe/Amsterdam'
const START = new Date('2026-11-29T10:00:00Z')
const END = new Date('2026-12-06T10:00:00Z')

const roots: Array<ReturnType<typeof createRoot>> = []

function renderStrip(now: string, props: { start?: Date; end?: Date; size?: DayStripSize } = {}): HTMLDivElement {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(now))
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  roots.push(root)
  act(() => {
    root.render(createElement(DayStrip, { start: props.start ?? START, end: props.end ?? END, size: props.size, timeZone: TZ }))
  })
  return host
}

const cellClasses = (host: HTMLElement): string[] =>
  Array.from(host.querySelectorAll('.day-strip-cell')).map((c) => c.className.replace('day-strip-cell ', ''))
const text = (host: HTMLElement): string => host.querySelector('.day-strip-text')?.textContent ?? ''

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

describe('DayStrip', () => {
  it('AC-061-4.1: cells and text agree for a 7-day plan with 5 days left', () => {
    const host = renderStrip('2026-12-01T09:00:00Z')
    expect(cellClasses(host)).toEqual([
      'is-past', 'is-past', 'is-remaining', 'is-remaining', 'is-remaining', 'is-remaining', 'is-last',
    ])
    const date = formatDate(END.toISOString(), { weekday: 'long', day: 'numeric', month: 'long', year: undefined, timeZone: TZ })
    expect(date).toContain('December')
    expect(date).toContain('6')
    expect(text(host)).toContain('5 days left')
    expect(text(host)).toContain(`Closes ${date}`)
  })

  it('AC-061-4.2: a 30-day plan renders 14 cells', () => {
    const host = renderStrip('2026-12-01T09:00:00Z', { start: new Date('2026-11-06T10:00:00Z') })
    expect(host.querySelectorAll('.day-strip-cell')).toHaveLength(14)
  })

  it('AC-061-4.3: cells are aria-hidden, the text line is not', () => {
    const host = renderStrip('2026-12-01T09:00:00Z')
    expect(host.querySelector('.day-strip-cells')?.getAttribute('aria-hidden')).toBe('true')
    const p = host.querySelector('.day-strip-text')
    expect(p?.getAttribute('aria-hidden')).toBeNull()
    expect(text(host).length).toBeGreaterThan(0)
  })

  it('EC-061-4.1: after expiry every cell is past and the text says Closed', () => {
    const host = renderStrip('2026-12-07T09:00:00Z')
    expect(cellClasses(host).every((c) => c === 'is-past')).toBe(true)
    expect(text(host)).toContain('Closed')
    expect(text(host)).not.toContain('left')
  })

  it('EC-061-4.2: last day says Closes today, the day before says 1 day left', () => {
    const today = renderStrip('2026-12-06T06:00:00Z')
    expect(cellClasses(today).filter((c) => c !== 'is-past')).toEqual(['is-last'])
    expect(text(today)).toBe('Closes today')

    const before = renderStrip('2026-12-05T06:00:00Z')
    expect(text(before)).toContain('1 day left')
    expect(text(before)).not.toContain('1 days')
  })

  it('EC-061-4.4: re-renders at the next local midnight', () => {
    const host = renderStrip('2026-12-01T22:59:00Z')
    expect(text(host)).toContain('5 days left')
    act(() => {
      vi.advanceTimersByTime(2 * 60_000)
    })
    expect(text(host)).toContain('4 days left')
    expect(cellClasses(host).filter((c) => c === 'is-past')).toHaveLength(3)
  })

  it('refreshes now when start/end props change on an expired strip', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-07T09:00:00Z'))
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    roots.push(root)
    act(() => {
      root.render(createElement(DayStrip, { start: START, end: END, timeZone: TZ }))
    })
    expect(text(host)).toContain('Closed')
    vi.setSystemTime(new Date('2026-12-08T09:00:00Z'))
    act(() => {
      root.render(
        createElement(DayStrip, {
          start: new Date('2026-12-08T08:00:00Z'),
          end: new Date('2026-12-13T08:00:00Z'),
          timeZone: TZ,
        }),
      )
    })
    expect(text(host)).not.toContain('Closed')
    expect(text(host)).toContain('5 days left')
  })

  it('re-arms the timer when a tick fires before the boundary (clock moved back)', () => {
    const host = renderStrip('2026-12-01T22:59:00Z')
    expect(text(host)).toContain('5 days left')
    vi.setSystemTime(new Date('2026-12-01T22:00:00Z'))
    act(() => {
      vi.advanceTimersByTime(2 * 60_000)
    })
    expect(text(host)).toContain('5 days left')
    act(() => {
      vi.advanceTimersByTime(59 * 60_000)
    })
    expect(text(host)).toContain('4 days left')
  })

  it('sizes: large and compact classes, compact shows the headline only, default is normal', () => {
    const large = renderStrip('2026-12-01T09:00:00Z', { size: 'large' })
    expect(large.querySelector('.day-strip')?.classList.contains('day-strip-large')).toBe(true)
    expect(text(large)).toContain('Closes')

    const compact = renderStrip('2026-12-01T09:00:00Z', { size: 'compact' })
    expect(compact.querySelector('.day-strip')?.classList.contains('day-strip-compact')).toBe(true)
    expect(text(compact)).toBe('5 days left')

    const normal = renderStrip('2026-12-01T09:00:00Z')
    expect(normal.querySelector('.day-strip')?.classList.contains('day-strip-normal')).toBe(true)
  })
})
