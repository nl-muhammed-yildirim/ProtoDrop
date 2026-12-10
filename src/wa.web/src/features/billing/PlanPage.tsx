import { useEffect, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import i18n from '../../core/i18n/init'
import { getTraceParent } from '../../core/traceparent'
import { formatBytes, formatBytesShort } from '../../core/upload/formatBytes'
import { checkoutTargets, fetchPlanCatalog, formatMoney, priceFor } from './planCatalog'
import type { IntervalCode, PlanCatalogItemDto } from './planCatalog'
import { hasManageBilling, meterState, planNameKey } from './planUsage'
import type { PlanUsageDto } from './planUsage'

// Fixed-port absolute base, same precedent as ProfilePage ME_BASE (TA-4.2 billing routes).
const BILLING_BASE = `${API_BASE}/billing`

interface PlanPageProps {
  /** Tests inject a spy; the default performs the full-page redirect to Stripe. */
  onRedirect?: (url: string) => void
}

function defaultRedirect(url: string): void {
  window.location.assign(url)
}

interface MeterProps {
  label: string
  used: number
  allowed: number | null
  format: (n: number) => string
  testId: string
}

function Meter({ label, used, allowed, format, testId }: MeterProps) {
  const state = meterState(used, allowed)
  const text = i18n.t('billing.meter.usedOf', {
    used: format(used),
    allowed: allowed === null ? i18n.t('billing.meter.unlimited') : format(allowed),
  })
  const toneClass = state.tone === 'full' ? ' bp-meter-full' : state.tone === 'over' ? ' bp-meter-over' : ''
  const aria =
    allowed === null
      ? { 'aria-valuemin': 0, 'aria-valuetext': text }
      : { 'aria-valuemin': 0, 'aria-valuemax': allowed, 'aria-valuenow': Math.min(used, allowed), 'aria-valuetext': text }
  return (
    <div className={`bp-meter${toneClass}`} role="meter" aria-label={label} data-testid={testId} {...aria}>
      <div className="bp-meter-label">{label}</div>
      <div className="bp-meter-bar"><div className="bp-meter-fill" style={{ width: `${state.percent}%` }} /></div>
      <div className="bp-meter-text">{text}</div>
    </div>
  )
}

interface Selection {
  planCode: string
  interval: IntervalCode
}

function planDisplayName(plan: PlanCatalogItemDto): string {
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

/**
 * US-020-03 (UI-Reference §5.7) + US-066-02 (FR-066-2, AC-066-2.1 to 2.3, EC-066-2.1 to 2.3): plan screen at /account/plan.
 * Reads GET /billing/plan (live usage) and GET /plans (public catalogue), renders two meters and a Free / Pro / Business
 * comparison table with a Monthly / Annual switch. A Free user gets one checkout button per plan (POST /billing/checkout with
 * that plan and interval); Pro and Business get Manage billing (Billing Portal). A failed checkout keeps the selection.
 */
export function PlanPage({ onRedirect = defaultRedirect }: PlanPageProps) {
  const [usage, setUsage] = useState<PlanUsageDto | null>(null)
  const [loadFailed, setLoadFailed] = useState(false)
  const [catalog, setCatalog] = useState<PlanCatalogItemDto[] | null>(null)
  const [catalogFailed, setCatalogFailed] = useState(false)
  const [interval, setIntervalValue] = useState<IntervalCode>('monthly')
  const [selection, setSelection] = useState<Selection | null>(null)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<'checkout' | 'portal' | null>(null)

  useEffect(() => {
    let cancelled = false
    fetch(`${BILLING_BASE}/plan`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      .then(async (res) => {
        if (!res.ok) throw new Error('load failed')
        const dto = (await res.json()) as PlanUsageDto
        if (!cancelled) setUsage(dto)
      })
      .catch(() => { if (!cancelled) setLoadFailed(true) })
    fetchPlanCatalog()
      .then((plans) => { if (!cancelled) setCatalog(plans) })
      .catch(() => { if (!cancelled) setCatalogFailed(true) })
    return () => { cancelled = true }
  }, [])

  async function checkout(planCode: string) {
    // The selection is kept on failure (EC-066-2.3): a retry sends the same plan and interval.
    setSelection({ planCode, interval })
    setBusy(true)
    setFailure(null)
    try {
      const res = await fetch(`${BILLING_BASE}/checkout`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
        credentials: 'include',
        body: JSON.stringify({ planCode, interval }),
      })
      if (!res.ok) throw new Error('checkout failed')
      const url = ((await res.json()) as { url?: string | null }).url ?? null
      if (!url) throw new Error('no url')
      onRedirect(url)
    } catch {
      setFailure('checkout')
    } finally {
      setBusy(false)
    }
  }

  async function openPortal() {
    setBusy(true)
    setFailure(null)
    try {
      const res = await fetch(`${BILLING_BASE}/portal`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error('portal failed')
      const url = ((await res.json()) as { url?: string | null }).url ?? null
      if (!url) throw new Error('no url')
      onRedirect(url)
    } catch {
      setFailure('portal')
    } finally {
      setBusy(false)
    }
  }

  if (loadFailed) {
    return (
      <div className="bp">
        <h1 className="pf-heading">{i18n.t('billing.plan.heading')}</h1>
        <p role="alert" className="bp-error">{i18n.t('billing.error.loadFailed')}</p>
      </div>
    )
  }
  if (!usage) {
    return (
      <div className="bp">
        <h1 className="pf-heading">{i18n.t('billing.plan.heading')}</h1>
      </div>
    )
  }

  const nameKey = planNameKey(usage.planCode)
  const planName = nameKey ? i18n.t(nameKey) : usage.planCode
  const storage = meterState(usage.storage.usedBytes, usage.storage.allowedBytes)
  const active = meterState(usage.activeTransfers.used, usage.activeTransfers.allowed)
  const atLimit = storage.tone !== 'normal' || active.tone !== 'normal'
  const plans = catalog ?? []
  const targets = checkoutTargets(usage.planCode, plans, interval)
  const manage = hasManageBilling(usage.planCode)
  const locale = i18n.language
  const count = new Intl.NumberFormat(locale)
  const unlimited = i18n.t('billing.compare.unlimited')
  const yes = i18n.t('billing.compare.yes')
  const no = i18n.t('billing.compare.no')
  const colClass = (code: string, header = false) => {
    const classes: string[] = []
    if (header && code === usage.planCode) classes.push('bp-col-current')
    if (selection?.planCode === code) classes.push('bp-col-selected')
    return classes.join(' ')
  }
  const selectedPlan = selection ? plans.find((p) => p.code === selection.planCode) : undefined
  const selectedName = selectedPlan ? planDisplayName(selectedPlan) : (selection?.planCode ?? '')

  return (
    <div className="bp">
      <h1 className="pf-heading">{i18n.t('billing.plan.heading')}</h1>
      <div className="bp-card">
        <p className="bp-current">{i18n.t('billing.plan.current', { name: planName })}</p>
        <Meter label={i18n.t('billing.meter.storage')} used={usage.storage.usedBytes} allowed={usage.storage.allowedBytes} format={formatBytes} testId="bp-meter-storage" />
        <Meter label={i18n.t('billing.meter.activeTransfers')} used={usage.activeTransfers.used} allowed={usage.activeTransfers.allowed} format={(n) => String(n)} testId="bp-meter-active" />
        {targets.length > 0 && atLimit && <p role="status" className="bp-at-limit">{i18n.t('billing.plan.atLimit')}</p>}
      </div>
      <section className="bp-compare" aria-labelledby="bp-compare-heading">
        <div className="bp-compare-head">
          <h2 id="bp-compare-heading">{i18n.t('billing.compare.heading')}</h2>
          <div className="bp-pills" role="group" aria-label={i18n.t('billing.plan.intervalLabel')}>
            <button type="button" className="bp-pill" aria-pressed={interval === 'monthly'} onClick={() => setIntervalValue('monthly')}>
              {i18n.t('billing.plan.monthly')}
            </button>
            <button type="button" className="bp-pill" aria-pressed={interval === 'annual'} onClick={() => setIntervalValue('annual')}>
              {i18n.t('billing.plan.annual')}
            </button>
          </div>
        </div>
        {catalogFailed && <p role="alert" className="bp-error">{i18n.t('billing.compare.loadFailed')}</p>}
        {catalog && (
          <div className="bp-compare-scroll" role="region" tabIndex={0} aria-labelledby="bp-compare-heading">
            <table className="bp-table">
              <thead>
                <tr>
                  <th scope="col">{i18n.t('billing.compare.featureColumn')}</th>
                  {plans.map((p) => {
                    const amount = priceFor(p, interval)
                    const priced = amount !== null && p.price.currency !== null
                    const priceText = priced
                      ? i18n.t(interval === 'annual' ? 'billing.compare.perYear' : 'billing.compare.perMonth', { price: formatMoney(amount, p.price.currency!, locale) })
                      : i18n.t('billing.compare.noPrice')
                    const seat = p.price.billedPer === 'seat' && p.price.perSeatMonthly !== null && p.price.currency !== null
                    return (
                      <th key={p.code} scope="col" className={colClass(p.code, true)} aria-describedby={p.code === usage.planCode ? `bp-current-${p.code}` : undefined}>
                        <span className="bp-plan-name">{planDisplayName(p)}</span>
                        <span className="bp-plan-price">{priceText}</span>
                        {seat && <span className="bp-plan-price">{i18n.t('billing.compare.perSeat', { price: formatMoney(p.price.perSeatMonthly!, p.price.currency!, locale) })}</span>}
                        {p.code === usage.planCode && <span className="bp-current-tag" id={`bp-current-${p.code}`}>{i18n.t('billing.compare.yourPlan')}</span>}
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
                <FeatureRow label={i18n.t('billing.compare.rowStorage')} plans={plans} colClass={colClass} cell={(p) => formatBytesShort(p.limits.storageQuota)} />
                <FeatureRow label={i18n.t('billing.compare.rowActiveTransfers')} plans={plans} colClass={colClass} cell={(p) => (p.limits.activeTransfersMax === null ? unlimited : count.format(p.limits.activeTransfersMax))} />
                <FeatureRow label={i18n.t('billing.compare.rowScheduling')} plans={plans} colClass={colClass} cell={(p) => (p.features.scheduling ? yes : no)} />
                <FeatureRow label={i18n.t('billing.compare.rowBranding')} plans={plans} colClass={colClass} cell={(p) => (p.features.branding ? yes : no)} />
                <FeatureRow label={i18n.t('billing.compare.rowAnalytics')} plans={plans} colClass={colClass} cell={(p) => (p.features.analytics ? yes : no)} />
                <FeatureRow label={i18n.t('billing.compare.rowCollect')} plans={plans} colClass={colClass} cell={(p) => (p.features.collect ? yes : no)} />
                <tr>
                  <td />
                  {plans.map((p) => (
                    <td key={p.code} className={colClass(p.code)}>
                      {targets.includes(p.code) && (
                        <button
                          type="button"
                          data-plan={p.code}
                          className={`bp-choose${p.code === 'business' ? ' bp-choose-outline' : ''}${atLimit ? ' bp-upgrade-highlight' : ''}`}
                          disabled={busy}
                          onClick={() => void checkout(p.code)}
                        >
                          {i18n.t('billing.compare.choose', { name: planDisplayName(p) })}
                        </button>
                      )}
                    </td>
                  ))}
                </tr>
              </tbody>
            </table>
          </div>
        )}
        {manage && (
          <button type="button" className="bp-upgrade bp-manage" disabled={busy} onClick={() => void openPortal()}>
            {i18n.t('billing.plan.manageBilling')}
          </button>
        )}
        {catalog && <p className="bp-note">{i18n.t('billing.compare.footnote')}</p>}
        {failure === 'checkout' && <p role="alert" className="bp-error">{i18n.t('billing.compare.checkoutFailed', { name: selectedName })}</p>}
        {failure === 'portal' && <p role="alert" className="bp-error">{i18n.t('billing.error.upgradeFailed')}</p>}
      </section>
    </div>
  )
}

export default PlanPage
