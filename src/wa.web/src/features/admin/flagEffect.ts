// T-069-03-02 (AC-069-3.2): the effect line of a flag draft, shown before Save.
import i18n from '../../core/i18n/init'
import { formatBytesShort } from '../../core/upload/formatBytes'
import type { FlagRowDto } from './adminData'

// Byte / day fields of LimitsRecord (src/wa.domain/LimitsRecord.cs) — field names only, no limit values.
const BYTE_FIELDS = new Set(['maxTransferSize', 'maxSingleFile', 'maxZipSize', 'storageQuota', 'maxLogoSize'])
const DAY_FIELDS = new Set(['retentionDays', 'graceDays'])
// Fields where the server also accepts -1 (FlagValueRules.UnlimitedSentinelFields).
const UNLIMITED_FIELDS = new Set(['maxDownloads', 'activeTransfersMax'])

function limitField(key: string): string {
  return key.split('.').slice(2).join('.')
}

/** True when the server would accept the whole-number draft: above 0, or -1 on an unlimited-capable field (FlagValueRules.IsValid). */
function isAcceptedInt(row: FlagRowDto, trimmed: string): boolean {
  const n = Number(trimmed)
  return n > 0 || (n === -1 && UNLIMITED_FIELDS.has(limitField(row.key)))
}

/** DOM id of a flag's value control — keys contain dots, so anything outside [A-Za-z0-9_-] becomes '-'. */
export function flagDomId(key: string): string {
  return `ad-fl-${key.replace(/[^A-Za-z0-9_-]/g, '-')}`
}

/** Human form of a raw flag value; null when an int row's raw value is not a whole number. */
export function describeFlagValue(row: FlagRowDto, raw: string): string | null {
  if (row.type === 'int') {
    const trimmed = raw.trim()
    if (!/^-?\d+$/.test(trimmed)) return null
    const n = Number(trimmed)
    if (n === -1) return i18n.t('admin.flags.unlimited')
    const field = limitField(row.key)
    if (BYTE_FIELDS.has(field)) return formatBytesShort(n)
    if (DAY_FIELDS.has(field)) return i18n.t('admin.flags.days', { count: n })
    return new Intl.NumberFormat(i18n.language).format(n)
  }
  if (raw === 'true') return i18n.t('admin.flags.on')
  if (raw === 'false') return i18n.t('admin.flags.off')
  return raw
}

/** The effect sentence for a draft: invalid, unchanged ("Now: …") or changed ("After saving: … (now …)"). */
export function flagEffect(row: FlagRowDto, draft: string): string {
  const next = describeFlagValue(row, draft)
  if (next === null) return i18n.t('admin.flags.effectInvalid')
  if (row.type === 'int' && !isAcceptedInt(row, draft.trim())) return i18n.t('admin.flags.effectInvalid')
  const current = describeFlagValue(row, row.value) ?? row.value
  if (draft === row.value) return i18n.t('admin.flags.effectCurrent', { value: current })
  return i18n.t('admin.flags.effectChange', { next, current })
}
