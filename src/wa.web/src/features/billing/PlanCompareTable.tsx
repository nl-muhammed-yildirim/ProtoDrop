import type { ReactNode } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytesShort } from '../../core/upload/formatBytes'
import { formatMoney, priceFor } from './planCatalog'
import type { IntervalCode, PlanCatalogItemDto } from './planCatalog'
import { planNameKey } from './planUsage'

/** Localised plan name for a catalogue plan, falling back to the server name for unknown codes. */
export function planDisplayName(plan: PlanCatalogItemDto): string {
  const key = planNameKey(plan.code)
  return key ? i18n.t(key) : plan.name
}

/** One comparison row: label cell plus one value cell per catalogue plan. */
function FeatureRow({ label, plans, cell, colClass }: { label: string; plans: PlanCatalogItemDto[]; cell: (plan: PlanCatalogItemDto) => string; colClass: (code: string) => string }) {
  return (
    <tr>
      <th scope="row">{label}</th>
      {plans.map((p) => <td key={p.code} className={colClass(p.code)}>{cell(p)}</td>)}
    </tr>
  )
}

/** The Monthly / Annual switch shared by the plan page and the landing Plans band. */
export function IntervalPills({ interval, onChange }: { interval: IntervalCode; onChange: (next: IntervalCode) => void }) {
  return (
    <div className="bp-pills" role="group" aria-label={i18n.t('billing.plan.intervalLabel')}>
      <button type="button" className="bp-pill" aria-pressed={interval === 'monthly'} onClick={() => onChange('monthly')}>
        {i18n.t('billing.plan.monthly')}
      </button>
      <button type="button" className="bp-pill" aria-pressed={interval === 'annual'} onClick={() => onChange('annual')}>
        {i18n.t('billing.plan.annual')}
      </button>
    </div>
  )
}

export interface PlanCompareTableProps {
  plans: PlanCatalogItemDto[]
  interval: IntervalCode
  /** Id of the heading that names the scroll region. */
  labelledBy: string
  /** Plan code to mark as "Your plan". */
  currentCode?: string
  /** Plan code whose column is highlighted (pending checkout). */
  selectedCode?: string | null
  /** EC-062-3.1: show the plan name only when a plan has no price for the interval (no "No price set" line). */
  hideMissingPrice?: boolean
  /** Landing only: sub-line under the Free plan name (e.g. "Free, no account needed"). */
  freeNote?: string
  /** Landing only: label for the Storage row; defaults to the plan page label. */
  storageLabel?: string
  /** Landing only: set false to drop the Active transfers row. Defaults to true. */
  showActiveTransfers?: boolean
  /** Rows rendered after the limit rows and before the action row. */
  extraRows?: ReactNode
  /** Content of the action cell for a plan (button, link, or null). */
  renderAction: (plan: PlanCatalogItemDto) => ReactNode
}

/**
 * US-066-02 + US-062-03 (EC-062-3.1): the Free / Pro / Business comparison table shared by /account/plan and the
 * landing Plans band. Prices and limits come from GET /plans only; the table scrolls inside its own region.
 */
export function PlanCompareTable({ plans, interval, labelledBy, currentCode, selectedCode = null, hideMissingPrice = false, freeNote, storageLabel, showActiveTransfers = true, extraRows, renderAction }: PlanCompareTableProps) {
  const locale = i18n.language
  const count = new Intl.NumberFormat(locale)
  const unlimited = i18n.t('billing.compare.unlimited')
  const colClass = (code: string, header = false) => {
    const classes: string[] = []
    if (header && code === currentCode) classes.push('bp-col-current')
    if (selectedCode === code) classes.push('bp-col-selected')
    return classes.join(' ')
  }

  return (
    <div className="bp-compare-scroll" role="region" tabIndex={0} aria-labelledby={labelledBy}>
      <table className="bp-table">
        <thead>
          <tr>
            <th scope="col">{i18n.t('billing.compare.featureColumn')}</th>
            {plans.map((p) => {
              const amount = priceFor(p, interval)
              const priced = amount !== null && p.price.currency !== null
              const isFree = p.code === 'free'
              const priceText = isFree ? (freeNote ?? null) : priced
                ? i18n.t(interval === 'annual' ? 'billing.compare.perYear' : 'billing.compare.perMonth', { price: formatMoney(amount, p.price.currency!, locale) })
                : hideMissingPrice ? null : i18n.t('billing.compare.noPrice')
              const seat = p.price.billedPer === 'seat' && p.price.perSeatMonthly !== null && p.price.currency !== null
              const isCurrent = p.code === currentCode
              return (
                <th key={p.code} scope="col" className={colClass(p.code, true)} aria-describedby={isCurrent ? `bp-current-${p.code}` : undefined}>
                  <span className="bp-plan-name">{planDisplayName(p)}</span>
                  {priceText !== null && <span className="bp-plan-price">{priceText}</span>}
                  {seat && <span className="bp-plan-price">{i18n.t('billing.compare.perSeat', { price: formatMoney(p.price.perSeatMonthly!, p.price.currency!, locale) })}</span>}
                  {isCurrent && <span className="bp-current-tag" id={`bp-current-${p.code}`}>{i18n.t('billing.compare.yourPlan')}</span>}
                </th>
              )
            })}
          </tr>
        </thead>
        <tbody>
          <FeatureRow label={i18n.t('billing.compare.rowTransferSize')} plans={plans} colClass={colClass} cell={(p) => formatBytesShort(p.limits.maxTransferSize)} />
          <FeatureRow label={i18n.t('billing.compare.rowRetention')} plans={plans} colClass={colClass} cell={(p) => i18n.t('billing.compare.days', { count: p.limits.retentionDays })} />
          <FeatureRow label={i18n.t('billing.compare.rowDownloads')} plans={plans} colClass={colClass} cell={(p) => (p.limits.maxDownloads === null ? unlimited : count.format(p.limits.maxDownloads))} />
          <FeatureRow label={i18n.t('billing.compare.rowRecipients')} plans={plans} colClass={colClass} cell={(p) => count.format(p.limits.maxEmails)} />
          <FeatureRow label={storageLabel ?? i18n.t('billing.compare.rowStorage')} plans={plans} colClass={colClass} cell={(p) => formatBytesShort(p.limits.storageQuota)} />
          {showActiveTransfers && <FeatureRow label={i18n.t('billing.compare.rowActiveTransfers')} plans={plans} colClass={colClass} cell={(p) => (p.limits.activeTransfersMax === null ? unlimited : count.format(p.limits.activeTransfersMax))} />}
          {extraRows}
          <tr>
            <td />
            {plans.map((p) => <td key={p.code} className={colClass(p.code)}>{renderAction(p)}</td>)}
          </tr>
        </tbody>
      </table>
    </div>
  )
}
