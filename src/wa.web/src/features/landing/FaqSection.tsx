import { useId } from 'react'

import i18n from '../../core/i18n/init'

/**
 * US-062-05 (AC-062-5.1): the owner-approved FAQ entries. Copy lives in landing.faq.{item}Q / {item}A.
 * No storage-region entry on purpose (EC-062-5.1): that answer has to come from the owner.
 */
const ITEMS = ['account', 'recipient', 'link', 'retry'] as const

/**
 * US-062-05 (AC-062-5.1, AC-062-5.3): the "Before you send" FAQ, the last band of the empty landing. Static text
 * only: no props, no store reads and nothing focusable, so it is testable without fetches.
 */
export default function FaqSection() {
  const titleId = useId()
  const t = i18n.t.bind(i18n)

  return (
    <section id="lp-faq" className="lp-band lp-faq" aria-labelledby={titleId}>
      <div className="lp-wrap lp-g2">
        <h2 id={titleId} className="lp-h2">{t('landing.faq.title')}</h2>
        <ul className="lp-cases">
          {ITEMS.map((k) => (
            <li key={k}>
              <h3>{t(`landing.faq.${k}Q`)}</h3>
              <p className="lp-muted">{t(`landing.faq.${k}A`)}</p>
            </li>
          ))}
        </ul>
      </div>
    </section>
  )
}

export { FaqSection }
