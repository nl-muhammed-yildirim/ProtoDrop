import { useEffect, useId, useState, type MouseEvent } from 'react'

import { loadFeatureGates, useFeatureGate } from '../../core/features/featureGates'
import i18n from '../../core/i18n/init'
import { isPlainLeftClick } from '../../core/ui/linkClick'
import { IntervalPills, PlanCompareTable, planDisplayName } from '../billing/PlanCompareTable'
import { fetchPlanCatalog } from '../billing/planCatalog'
import type { IntervalCode, PlanCatalogItemDto } from '../billing/planCatalog'
import { PLAN_PATH } from '../billing/planRoute'

interface PlansSectionProps {
  /** In-app navigation (pushState + popstate, owned by App) for a plain click on a Choose link. */
  onNavigate: (path: string) => void
}

/**
 * US-062-03 (AC-062-3.1 to 3.3, EC-062-3.1, EC-062-3.2): the Plans band of the landing. Prices and limits come from
 * GET /plans (anonymous); when the catalogue is loading, empty or fails the band is absent (no fallback literals).
 * A plan without a price shows its name and limits only. The Collect row follows feature.collect. "Choose" links go
 * to the plan page, where a guest is asked to sign in first.
 */
export default function PlansSection({ onNavigate }: PlansSectionProps) {
  const titleId = useId()
  const t = i18n.t.bind(i18n)
  const [plans, setPlans] = useState<PlanCatalogItemDto[] | null>(null)
  const [interval, setIntervalValue] = useState<IntervalCode>('monthly')
  const collectOn = useFeatureGate('feature.collect')

  useEffect(() => {
    let cancelled = false
    void loadFeatureGates()
    fetchPlanCatalog()
      .then((p) => { if (!cancelled) setPlans(p) })
      .catch(() => { /* optional content: stay absent */ })
    return () => { cancelled = true }
  }, [])

  if (!plans || plans.length === 0) return null

  const onChoose = (e: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    onNavigate(PLAN_PATH)
  }

  return (
    <section id="lp-plans" className="lp-band lp-band-alt lp-plans" aria-labelledby={titleId}>
      <div className="lp-wrap">
        <div className="lp-plans-head">
          <h2 id={titleId} className="lp-h2">{t('landing.plans.title')}</h2>
          <IntervalPills interval={interval} onChange={setIntervalValue} />
        </div>
        <PlanCompareTable
          plans={plans}
          interval={interval}
          labelledBy={titleId}
          hideMissingPrice
          freeNote={t('landing.plans.freeNote')}
          storageLabel={t('landing.plans.rowStorage')}
          showActiveTransfers={false}
          extraRows={(
            <>
              <tr className="lp-plans-password">
                <th scope="row">{t('landing.plans.rowPassword')}</th>
                {plans.map((p) => <td key={p.code}>{t('landing.plans.yes')}</td>)}
              </tr>
              {collectOn && (
                <tr className="lp-plans-collect">
                  <th scope="row">{t('landing.plans.rowCollect')}</th>
                  <td colSpan={plans.length}>{t('landing.collect.plans')}</td>
                </tr>
              )}
            </>
          )}
          renderAction={(p) => p.code === 'free' ? null : (
            <a
              data-plan={p.code}
              className={`bp-choose bp-choose-link${p.code === 'business' ? ' bp-choose-outline' : ''}`}
              href={PLAN_PATH}
              onClick={onChoose}
            >
              {t('landing.plans.choose', { name: planDisplayName(p) })}
            </a>
          )}
        />
      </div>
    </section>
  )
}

export { PlansSection }
