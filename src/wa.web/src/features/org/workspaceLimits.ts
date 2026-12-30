import i18n from '../../core/i18n/init'
import { formatBytesShort } from '../../core/upload/formatBytes'
import type { PlanCatalogLimitsDto } from '../billing/planCatalog'
import './workspaceListStrings'

/** T-043-02-04: the override wire keys; mirror of WorkspaceLimitsOverrides.Keys (wa.domain), in the server's order. */
export const OVERRIDE_KEYS = ['maxTransferSize', 'maxZipSize', 'retentionDays', 'storageQuota', 'activeTransfersMax'] as const

export type OverrideKey = (typeof OVERRIDE_KEYS)[number]

/** Present override values by wire key; absent = inherited. */
export type LimitsOverrides = Partial<Record<OverrideKey, number>>

/** One GB in the editor is 1024^3 bytes, as formatBytesShort shows sizes. */
export const GIB = 1024 ** 3

type Unit = 'gb' | 'days' | 'count'

const UNIT: Record<OverrideKey, Unit> = {
  maxTransferSize: 'gb',
  maxZipSize: 'gb',
  retentionDays: 'days',
  storageQuota: 'gb',
  activeTransfersMax: 'count',
}

const LABEL_KEY: Record<OverrideKey, string> = {
  maxTransferSize: 'org.workspaces.limitMaxTransferSize',
  maxZipSize: 'org.workspaces.limitMaxZipSize',
  retentionDays: 'org.workspaces.limitRetentionDays',
  storageQuota: 'org.workspaces.limitStorageQuota',
  activeTransfersMax: 'org.workspaces.limitActiveTransfersMax',
}

/** The unit of a key's editor field. */
export function unitOf(key: OverrideKey): Unit {
  return UNIT[key]
}

/** The localized name of a limit. */
export function limitLabel(key: OverrideKey): string {
  return i18n.t(LABEL_KEY[key])
}

const isKey = (k: string): k is OverrideKey => (OVERRIDE_KEYS as readonly string[]).includes(k)

/** Reads the wire object: absent gives {}; a non-object, an unknown key or a non-integer value gives null. */
export function readOverrides(json: unknown): LimitsOverrides | null {
  if (json === undefined) return {}
  if (typeof json !== 'object' || json === null || Array.isArray(json)) return null
  const out: LimitsOverrides = {}
  for (const [k, v] of Object.entries(json)) {
    if (!isKey(k) || typeof v !== 'number' || !Number.isSafeInteger(v)) return null
    out[k] = v
  }
  return out
}

/** Number of present overrides. */
export function overrideCount(o: LimitsOverrides): number {
  return OVERRIDE_KEYS.filter((k) => o[k] !== undefined).length
}

/** EC-043-5: any present override of 0 stops sends from the workspace. */
export function sendsDisabled(o: LimitsOverrides): boolean {
  return OVERRIDE_KEYS.some((k) => o[k] === 0)
}

/** The editor text of a stored value; blank when inherited. */
export function fieldText(key: OverrideKey, value: number | undefined): string {
  if (value === undefined) return ''
  return UNIT[key] === 'gb' ? String(Number((value / GIB).toFixed(3))) : String(value)
}

export type ParsedFields = { overrides: LimitsOverrides } | { invalid: OverrideKey[] }

/** Parses the editor texts. Blank = inherit; an unedited text keeps the stored value; ranges stay server-side. */
export function parseFields(texts: Record<OverrideKey, string>, initial: LimitsOverrides): ParsedFields {
  const overrides: LimitsOverrides = {}
  const invalid: OverrideKey[] = []
  for (const key of OVERRIDE_KEYS) {
    const text = texts[key].trim()
    if (text === '') continue
    const stored = initial[key]
    if (stored !== undefined && text === fieldText(key, stored)) {
      overrides[key] = stored
      continue
    }
    const unit = UNIT[key]
    if (unit === 'gb') {
      const v = Number(text.replace(',', '.'))
      const bytes = Math.round(v * GIB)
      if (!Number.isFinite(v) || v < 0 || bytes > Number.MAX_SAFE_INTEGER) invalid.push(key)
      else overrides[key] = bytes
    } else if (!/^-?\d+$/.test(text)) {
      invalid.push(key)
    } else {
      const v = Number(text)
      if (!Number.isSafeInteger(v) || v < (unit === 'count' ? -1 : 0)) invalid.push(key)
      else overrides[key] = v
    }
  }
  return invalid.length > 0 ? { invalid } : { overrides }
}

function daysText(n: number): string {
  return i18n.t('org.workspaces.days', { count: n })
}

/** The "inherited: …" hint of a field for the plan selected in the editor; no number when the value is unknown. */
export function inheritedText(key: OverrideKey, limits: PlanCatalogLimitsDto | null): string {
  const none = i18n.t('org.workspaces.inheritedNone')
  if (limits === null || key === 'maxZipSize') return none
  let value: string
  if (key === 'maxTransferSize') value = formatBytesShort(limits.maxTransferSize)
  else if (key === 'storageQuota') value = formatBytesShort(limits.storageQuota)
  else if (key === 'retentionDays') value = daysText(limits.retentionDays)
  else value = limits.activeTransfersMax === null || limits.activeTransfersMax === -1 ? i18n.t('org.workspaces.unlimited') : String(limits.activeTransfersMax)
  return i18n.t('org.workspaces.inherited', { value })
}

function valueText(key: OverrideKey, value: number): string {
  const unit = UNIT[key]
  if (unit === 'gb') return formatBytesShort(value)
  if (unit === 'days') return daysText(value)
  return value === -1 ? i18n.t('org.workspaces.unlimited') : String(value)
}

/** "Storage quota 1 GB · Retention 3 days": the saved overrides in key order. */
export function overrideSummary(o: LimitsOverrides): string {
  return OVERRIDE_KEYS.filter((k) => o[k] !== undefined).map((k) => `${limitLabel(k)} ${valueText(k, o[k] as number)}`).join(' · ')
}
