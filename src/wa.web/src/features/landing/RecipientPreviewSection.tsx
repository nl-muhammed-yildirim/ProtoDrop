import { useId } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytesShort } from '../../core/upload/formatBytes'
import type { GuestLimits } from '../../core/upload/planLimits'

/** Illustrative sample rows for the preview (example data, not limits). */
const SAMPLE_FILES = [
  { ext: 'ZIP', name: 'wedding-selects.zip', size: 1932735283 },
  { ext: 'MP4', name: 'ceremony.mp4', size: 671088640 },
  { ext: 'PDF', name: 'print-guide.pdf', size: 4404019 },
] as const

/**
 * US-062-02 (AC-062-2.2): static example of what a recipient sees. Plain text only: no visitor data, no
 * fetches and no interactive elements, so nothing here can be mistaken for a working download page.
 */
export default function RecipientPreviewSection({ limits }: { limits: GuestLimits }) {
  const titleId = useId()
  const t = i18n.t.bind(i18n)

  return (
    <section className="lp-band lp-preview" aria-labelledby={titleId}>
      <div className="lp-wrap lp-g2">
        <div className="lp-intro">
          <h2 id={titleId} className="lp-h2">{t('landing.preview.title')}</h2>
          <p>{t('landing.preview.body')}</p>
          <p>{t('landing.preview.password')}</p>
        </div>
        <figure className="lp-sheet" aria-label={t('landing.preview.exampleAria')}>
          <p className="lp-from">{t('recipient.active.fromHeading')}{t('landing.preview.sampleSender')}</p>
          <blockquote className="lp-note">{t('landing.preview.sampleNote')}</blockquote>
          <ul className="lp-files">
            {SAMPLE_FILES.map((f) => (
              <li key={f.name}>
                <span className="lp-ft" aria-hidden="true">{f.ext}</span>
                <span className="lp-name">{f.name}</span>
                <span className="lp-size">{formatBytesShort(f.size)}</span>
              </li>
            ))}
          </ul>
          <p className="lp-left">{t('recipient.active.downloadsLeft', { count: limits.maxDownloads })}</p>
        </figure>
      </div>
    </section>
  )
}

export { RecipientPreviewSection }
