// @vitest-environment jsdom
import { afterEach, describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { formatSignedAt } from './signedAt'

const ISO = '2026-12-25T10:01:00Z'

describe('formatSignedAt (US-031-02)', () => {
  afterEach(async () => { await i18n.changeLanguage('en') })

  it('same instant, two locales: different text, same moment (US-031-02 AC 2)', async () => {
    const moment = new Date(ISO)
    const opts: Intl.DateTimeFormatOptions = { month: '2-digit', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit' }
    await i18n.changeLanguage('en')
    const en = formatSignedAt(ISO)
    await i18n.changeLanguage('de')
    const de = formatSignedAt(ISO)
    expect(en).not.toBe(de)
    expect(en).toBe(new Intl.DateTimeFormat('en', opts).format(moment))
    expect(de).toBe(new Intl.DateTimeFormat('de', opts).format(moment))
  })

  it('includes the time, not only the date', () => {
    expect(formatSignedAt(ISO)).toMatch(/\d{1,2}[:.]\d{2}/)
  })

  it('unparsable value formats to empty', () => {
    expect(formatSignedAt('x')).toBe('')
  })
})
