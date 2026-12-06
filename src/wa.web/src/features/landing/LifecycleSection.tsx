import { useId } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytesShort } from '../../core/upload/formatBytes'
import type { GuestLimits } from '../../core/upload/planLimits'

/**
 * US-062-02 (AC-062-2.1/2.3): the lifecycle band under the landing drop zone. Every number comes from
 * the `limits` prop; the locale strings only carry placeholders. Purely explanatory, no interactive elements.
 */
export default function LifecycleSection({ limits }: { limits: GuestLimits }) {
  const titleId = useId()
  const t = i18n.t.bind(i18n)
  const r = limits.retentionDays
  const g = limits.graceDays

  const cells = [
    ...Array.from({ length: r }, (_, i) => (
      <span key={`live-${i}`} className={'day-strip-cell' + (i === r - 1 ? ' is-last' : '')} />
    )),
    ...Array.from({ length: g }, (_, i) => <span key={`grace-${i}`} className="day-strip-cell is-grace" />),
  ]

  return (
    <section className="lp-band lp-band-alt lp-lifecycle" aria-labelledby={titleId}>
      <div className="lp-wrap">
        <div className="lp-intro">
          <h2 id={titleId} className="lp-h2">{t('landing.lifecycle.title')}</h2>
          <p className="lp-lead">{t('landing.lifecycle.lead')}</p>
        </div>
        <div className="day-strip day-strip-large lp-strip" aria-hidden="true">
          <div className="day-strip-cells">{cells}</div>
        </div>
        <div className="lp-g3">
          <div className="lp-step">
            <h3>{t('landing.lifecycle.liveTitle', { days: r })}</h3>
            <p className="lp-muted">
              {t('landing.lifecycle.liveBody', { downloads: limits.maxDownloads, zip: formatBytesShort(limits.maxZipSize) })}
            </p>
          </div>
          <div className="lp-step">
            <h3>{t('landing.lifecycle.closeTitle', { day: r })}</h3>
            <p className="lp-muted">{t('landing.lifecycle.closeBody')}</p>
            <p className="lp-muted lp-account">{t('landing.lifecycle.closeAccount')}</p>
          </div>
          <div className="lp-step">
            <h3>{t('landing.lifecycle.deleteTitle', { day: r + g })}</h3>
            <p className="lp-muted">{t('landing.lifecycle.deleteBody', { grace: g })}</p>
            <p className="lp-muted lp-account">{t('landing.lifecycle.deleteAccount')}</p>
          </div>
        </div>
      </div>
    </section>
  )
}

export { LifecycleSection }
