/**
 * US-066-02 (FR-066-2): client side of the public plan catalogue, GET /api/v1/plans (TA-4.2 #34).
 * The DTOs mirror the wire shape; every price and limit on the plan page comes from here (golden rule 2).
 * Pure helpers, no React, no window.
 */
import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

export type IntervalCode = 'monthly' | 'annual'

export interface PlanCatalogPriceDto {
  currency: string | null
  /** Minor units (cents); null = no price set for that interval. */
  monthly: number | null
  annual: number | null
  perSeatMonthly: number | null
  billedPer: 'plan' | 'seat'
}

export interface PlanCatalogLimitsDto {
  maxTransferSize: number
  maxSingleFile: number
  storageQuota: number
  retentionDays: number
  /** null = unlimited. */
  maxDownloads: number | null
  maxEmails: number
  /** null = unlimited. */
  activeTransfersMax: number | null
}

export interface PlanCatalogFeaturesDto {
  scheduling: boolean
  branding: boolean
  analytics: boolean
  collect: boolean
}

export interface PlanCatalogItemDto {
  code: string
  name: string
  price: PlanCatalogPriceDto
  limits: PlanCatalogLimitsDto
  features: PlanCatalogFeaturesDto
}

export const PLANS_URL = `${API_BASE}/plans`

/** GET /plans. Anonymous endpoint: no credentials are sent. A malformed body gives an empty list. */
export async function fetchPlanCatalog(): Promise<PlanCatalogItemDto[]> {
  const res = await fetch(PLANS_URL, { headers: { traceparent: getTraceParent() } })
  if (!res.ok) throw new Error('plans load failed')
  const body = (await res.json()) as { plans?: unknown }
  return Array.isArray(body.plans) ? (body.plans as PlanCatalogItemDto[]) : []
}

/** The plan's price in minor units for the interval, or null when none is set. */
export function priceFor(plan: PlanCatalogItemDto, interval: IntervalCode): number | null {
  return interval === 'annual' ? plan.price.annual : plan.price.monthly
}

/**
 * Formats a minor-unit amount in the viewer's locale. The currency's own minor-unit exponent is used
 * (JPY has 0, USD has 2); ".00" is dropped only for whole amounts, so "$9" stays "$9" and "$9.50" keeps its cents.
 */
export function formatMoney(minor: number, currency: string, locale: string): string {
  const exponent = new Intl.NumberFormat(locale, { style: 'currency', currency }).resolvedOptions().maximumFractionDigits ?? 2
  const major = minor / 10 ** exponent
  const whole = Number.isInteger(major)
  return new Intl.NumberFormat(locale, {
    style: 'currency',
    currency,
    ...(whole ? { minimumFractionDigits: 0, maximumFractionDigits: 0 } : {}),
  }).format(major)
}

/**
 * Plan codes that get a checkout button: only a Free user is offered one, never for Free or the current plan,
 * and only where the catalogue has a price for the chosen interval.
 */
export function checkoutTargets(currentCode: string, plans: PlanCatalogItemDto[], interval: IntervalCode): string[] {
  if (currentCode !== 'free') return []
  return plans.filter((p) => p.code !== 'free' && p.code !== currentCode && priceFor(p, interval) !== null).map((p) => p.code)
}
