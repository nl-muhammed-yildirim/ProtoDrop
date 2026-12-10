// @vitest-environment jsdom
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { afterEach, describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { PlanCompareTable } from './PlanCompareTable'
import { formatMoney } from './planCatalog'
import type { PlanCatalogItemDto } from './planCatalog'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const GB = 1024 * 1024 * 1024
let host: HTMLElement
let root: Root

function mount(el: React.ReactElement): void {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root.render(el) })
}

afterEach(() => {
  act(() => root.unmount())
  host.remove()
})

function plans(priced = true): PlanCatalogItemDto[] {
  const limits = (n: number, extra: Partial<PlanCatalogItemDto['limits']> = {}): PlanCatalogItemDto['limits'] => ({
    maxTransferSize: 5 * n * GB, maxSingleFile: 5 * n * GB, storageQuota: 7 * n * GB, retentionDays: 7 * n, maxDownloads: 7777, maxEmails: 11 * n, activeTransfersMax: 20 * n, ...extra,
  })
  const price = (monthly: number, annual: number) => (priced
    ? { currency: 'USD', monthly, annual, perSeatMonthly: null, billedPer: 'plan' as const }
    : { currency: null, monthly: null, annual: null, perSeatMonthly: null, billedPer: 'plan' as const })
  return [
    { code: 'free', name: 'Free', price: { currency: 'USD', monthly: 0, annual: 0, perSeatMonthly: null, billedPer: 'plan' }, limits: limits(1) },
    { code: 'pro', name: 'Pro', price: price(900, 9000), limits: limits(2) },
    { code: 'business', name: 'Business', price: price(1900, 19000), limits: limits(3, { maxDownloads: null }) },
  ]
}

describe('PlanCompareTable', () => {
  it('prices follow the interval and the region is labelled', () => {
    mount(<><h2 id="h">Plans</h2><PlanCompareTable plans={plans()} interval="monthly" labelledBy="h" renderAction={() => null} /></>)
    const region = host.querySelector('[role=region][tabindex="0"]')!
    expect(region.getAttribute('aria-labelledby')).toBe('h')
    expect(host.textContent).toContain(formatMoney(900, 'USD', 'en'))
    act(() => { root.render(<><h2 id="h">Plans</h2><PlanCompareTable plans={plans()} interval="annual" labelledBy="h" renderAction={() => null} /></>) })
    expect(host.textContent).toContain(formatMoney(9000, 'USD', 'en'))
    expect(host.textContent).not.toContain(formatMoney(900, 'USD', 'en') + ' ')
  })

  it('EC-062-3.1: hideMissingPrice drops the price lines and keeps the limits', () => {
    mount(<PlanCompareTable plans={plans(false)} interval="monthly" labelledBy="h" hideMissingPrice renderAction={() => null} />)
    expect(host.querySelectorAll('.bp-plan-price')).toHaveLength(0)
    expect(host.textContent).not.toContain(i18n.t('billing.compare.noPrice'))
    expect(host.textContent).toContain('7,777')
    expect(host.textContent).toContain(i18n.t('billing.compare.unlimited'))
  })

  it('without hideMissingPrice an unpriced plan says so', () => {
    mount(<PlanCompareTable plans={plans(false)} interval="monthly" labelledBy="h" renderAction={() => null} />)
    expect(host.textContent).toContain(i18n.t('billing.compare.noPrice'))
  })

  it('currentCode marks the column and the tag; omitted marks nothing', () => {
    mount(<PlanCompareTable plans={plans()} interval="monthly" labelledBy="h" currentCode="pro" renderAction={() => null} />)
    expect(host.querySelectorAll('th.bp-col-current')).toHaveLength(1)
    expect(host.textContent).toContain(i18n.t('billing.compare.yourPlan'))
    act(() => { root.render(<PlanCompareTable plans={plans()} interval="monthly" labelledBy="h" renderAction={() => null} />) })
    expect(host.querySelectorAll('.bp-col-current')).toHaveLength(0)
    expect(host.textContent).not.toContain(i18n.t('billing.compare.yourPlan'))
  })

  it('extraRows sit before the action row and renderAction fills the matching column', () => {
    mount(
      <PlanCompareTable
        plans={plans()}
        interval="monthly"
        labelledBy="h"
        extraRows={<tr className="extra"><th scope="row">x</th><td colSpan={3}>y</td></tr>}
        renderAction={(p) => (p.code === 'pro' ? <a className="act">go</a> : null)}
      />,
    )
    const rows = [...host.querySelectorAll('tbody tr')]
    expect(rows).toHaveLength(8)
    expect(rows[6].className).toBe('extra')
    const cells = [...rows[7].querySelectorAll('td')]
    expect(cells[2].querySelector('a.act')).not.toBeNull()
    expect(cells[1].textContent).toBe('')
    expect(cells[3].textContent).toBe('')
  })

  it('defaults keep the Active transfers row, the plain Storage label and no Free sub-line', () => {
    mount(<PlanCompareTable plans={plans()} interval="monthly" labelledBy="h" renderAction={() => null} />)
    const labels = [...host.querySelectorAll('tbody th[scope=row]')].map((n) => n.textContent)
    expect(labels).toContain(i18n.t('billing.compare.rowActiveTransfers'))
    expect(labels).toContain(i18n.t('billing.compare.rowStorage'))
    expect(host.querySelectorAll('thead .bp-plan-price')).toHaveLength(2)
  })

  it('freeNote, storageLabel and showActiveTransfers=false apply to the landing variant', () => {
    mount(<PlanCompareTable plans={plans()} interval="monthly" labelledBy="h" freeNote="Note" storageLabel="Store" showActiveTransfers={false} renderAction={() => null} />)
    const labels = [...host.querySelectorAll('tbody th[scope=row]')].map((n) => n.textContent)
    expect(labels).toContain('Store')
    expect(labels).not.toContain(i18n.t('billing.compare.rowActiveTransfers'))
    expect(host.querySelector('thead th:nth-child(2) .bp-plan-price')!.textContent).toBe('Note')
  })
})
