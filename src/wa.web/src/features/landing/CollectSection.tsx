import { useId, type MouseEvent } from 'react'

import i18n from '../../core/i18n/init'
import { isPlainLeftClick } from '../../core/ui/linkClick'
import { NEW_COLLECTION_PATH } from '../collections/collectionsRoute'

/**
 * US-062-04 (AC-062-4.1): the use cases listed next to the call to action. Copy lives in
 * landing.collect.{case}Title / {case}Body.
 */
const CASES = ['onboarding', 'events', 'audit'] as const

interface CollectSectionProps {
  /** In-app navigation (pushState + popstate, owned by App) for a plain click on the call to action. */
  onNavigate: (path: string) => void
}

/**
 * US-062-04 (AC-062-4.1, AC-062-4.3): the Collect band of the landing. The caller renders it only while
 * feature.collect is on (FeatureGate). The call to action is a real link to the create-collection route: a guest is
 * asked to sign in there, a Free user sees the plan requirement. No store reads, so it is testable without fetches.
 */
export default function CollectSection({ onNavigate }: CollectSectionProps) {
  const titleId = useId()
  const t = i18n.t.bind(i18n)

  const onCta = (e: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    onNavigate(NEW_COLLECTION_PATH)
  }

  return (
    <section id="lp-collect" className="lp-band lp-collect" aria-labelledby={titleId}>
      <div className="lp-wrap lp-g2">
        <div className="lp-intro">
          <h2 id={titleId} className="lp-h2">{t('landing.collect.title')}</h2>
          <p>{t('landing.collect.body')}</p>
          <div className="lp-row">
            <a className="lp-cta" href={NEW_COLLECTION_PATH} onClick={onCta}>{t('landing.collect.cta')}</a>
            <span className="lp-ink-muted">{t('landing.collect.plans')}</span>
          </div>
        </div>
        <ul className="lp-cases">
          {CASES.map((c) => (
            <li key={c}>
              <h3>{t(`landing.collect.${c}Title`)}</h3>
              <p className="lp-ink-muted">{t(`landing.collect.${c}Body`)}</p>
            </li>
          ))}
        </ul>
      </div>
    </section>
  )
}

export { CollectSection }
