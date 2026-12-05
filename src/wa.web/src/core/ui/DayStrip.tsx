/**
 * US-061-04 (AC-061-4.1, AC-061-4.2, AC-061-4.3, EC-061-4.1, EC-061-4.2, EC-061-4.4): day strip showing a transfer's
 * lifetime. Cells come from {@link countDays} (decorative, aria-hidden); a localized text line carries the meaning.
 * Re-renders itself at the next day boundary (or the expiry) so the strip never goes stale on a long-open page.
 */
import { useEffect, useMemo, useState } from 'react'
import { formatDate } from '../i18n/format'
import i18n from '../i18n/init'
import { countDays } from './dayCount'

/** Strip size: large (hero), normal (cards), compact (table rows, headline only). */
export type DayStripSize = 'large' | 'normal' | 'compact'

/** Props of {@link DayStrip}. */
export interface DayStripProps {
  /** Instant the transfer started. */
  start: Date
  /** Instant the transfer expires. */
  end: Date
  /** Visual size; default 'normal'. */
  size?: DayStripSize
  /** IANA zone used for day boundaries; default = the browser's zone. */
  timeZone?: string
  /** Extra class names for the root element. */
  className?: string
}

/** Renders the day strip cells plus the localized "N days left / closes on …" text. */
export function DayStrip({ start, end, size = 'normal', timeZone, className }: DayStripProps) {
  const [now, setNow] = useState(() => new Date())
  const [, setLang] = useState(i18n.language)
  // Re-render on a language switch so the text follows the active locale (TA-8.5).
  useEffect(() => {
    const onLang = (lng: string) => setLang(lng)
    i18n.on('languageChanged', onLang)
    return () => {
      i18n.off('languageChanged', onLang)
    }
  }, [])

  const startMs = start.getTime()
  const endMs = end.getTime()

  // New start/end props: refresh the clock so a strip with no pending timer (expired) never reuses a stale `now`.
  const [seen, setSeen] = useState({ startMs, endMs })
  if (seen.startMs !== startMs || seen.endMs !== endMs) {
    setSeen({ startMs, endMs })
    setNow(new Date())
  }

  const result = useMemo(
    () => countDays(new Date(startMs), new Date(endMs), now, timeZone),
    [startMs, endMs, now, timeZone],
  )
  const nextChangeMs = result.nextChange?.getTime() ?? null

  useEffect(() => {
    if (nextChangeMs === null) return undefined
    const delay = Math.max(0, nextChangeMs - Date.now()) + 1
    const id = setTimeout(() => setNow(new Date()), delay)
    return () => clearTimeout(id)
    // `now` is a dependency so a tick that fired early (clock moved back) re-arms the timer.
  }, [nextChangeMs, now])

  const dateText = Number.isNaN(endMs)
    ? ''
    : formatDate(new Date(endMs).toISOString(), {
        weekday: 'long',
        day: 'numeric',
        month: 'long',
        year: undefined,
        timeZone,
      })

  let headline: string
  let detail: string | null = null
  if (result.expired) {
    headline = i18n.t('ui.dayStrip.closedOn', { date: dateText })
  } else if (result.daysLeft === 0) {
    headline = i18n.t('ui.dayStrip.closesToday')
  } else {
    headline = i18n.t('ui.dayStrip.daysLeft', { count: result.daysLeft })
    detail = i18n.t('ui.dayStrip.closesOn', { date: dateText })
  }

  const rootClass = ['day-strip', `day-strip-${size}`, className].filter(Boolean).join(' ')

  return (
    <div className={rootClass}>
      <div className="day-strip-cells" aria-hidden="true">
        {result.cells.map((cell, i) => (
          <span key={i} className={`day-strip-cell is-${cell}`} />
        ))}
      </div>
      <p className="day-strip-text">
        <strong>{headline}</strong>
        {size !== 'compact' && detail ? ` ${detail}` : null}
      </p>
    </div>
  )
}
