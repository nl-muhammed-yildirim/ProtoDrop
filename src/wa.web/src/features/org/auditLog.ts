import i18n from '../../core/i18n/init'
import './auditLogStrings'
import './memberStrings'

/**
 * T-040-03-02 (F-ENT-003, FR-040-3/6/7): pure helpers of the Audit log screen: filter and query string, readable action
 * texts, file name, CSV row counter. No component, no fetch. The server stays the authority for every rule here.
 */

/** The action codes the server writes today (OrgAuditEntry). A code outside this set renders as its raw code. */
export const AUDIT_ACTIONS = [
  'org.created',
  'org.updated',
  'org.member.invited',
  'org.member.joined',
  'org.member.role_changed',
  'org.member.removed',
  'org.audit_exported',
  'workspace.created',
  'workspace.updated',
  'workspace.archived',
  'workspace.member_changed',
  'sso.config_changed',
  'sso.login_denied',
  'scim.secret_changed',
  'scim.user_synced',
  'scim.group_synced',
] as const

/** The entity types of the audit rows (OrgAuditEntry), with the label key of each. */
export const AUDIT_ENTITY_TYPES: { value: string; labelKey: string }[] = [
  { value: 'organization', labelKey: 'org.audit.entityOrganization' },
  { value: 'org_member', labelKey: 'org.audit.entityMember' },
  { value: 'org_invite', labelKey: 'org.audit.entityInvite' },
  { value: 'workspace', labelKey: 'org.audit.entityWorkspace' },
  { value: 'idp_config', labelKey: 'org.audit.entityIdpConfig' },
  { value: 'sso', labelKey: 'org.audit.entitySso' },
  { value: 'scim_user', labelKey: 'org.audit.entityScimUser' },
  { value: 'scim_group', labelKey: 'org.audit.entityScimGroup' },
]

/** Mirrors OrgAuditEntry.ExportMaxRows in wa.domain (FR-040-7). Shown in the too-large advice; the server is the authority. */
export const AUDIT_EXPORT_MAX_ROWS = 10_000

const HASH_SHOWN = 12

/** The audit filter as typed: every value is a string, empty means not set. */
export interface AuditFilter {
  actor: string
  action: string
  entityType: string
  from: string
  to: string
}

export const EMPTY_FILTER: AuditFilter = { actor: '', action: '', entityType: '', from: '', to: '' }

/** True when at least one filter value is set. */
export function isFiltered(f: AuditFilter): boolean {
  return [f.actor, f.action, f.entityType, f.from, f.to].some((v) => v.trim() !== '')
}

/** False only when both dates are set and the start is after the end (yyyy-MM-dd compares as text). */
export function filterRangeValid(f: AuditFilter): boolean {
  return !(f.from !== '' && f.to !== '' && f.from > f.to)
}

/** The query string (without "?") for the filter and an optional cursor: trimmed, non-empty values only, cursor last. */
export function auditQuery(f: AuditFilter, cursor: string | null): string {
  const p = new URLSearchParams()
  const add = (name: string, value: string): void => {
    const v = value.trim()
    if (v !== '') p.set(name, v)
  }
  add('actor', f.actor)
  add('action', f.action)
  add('entityType', f.entityType)
  add('from', f.from)
  add('to', f.to)
  if (cursor !== null && cursor !== '') p.set('cursor', cursor)
  return p.toString()
}

function roleLabel(value: unknown): string {
  if (value === 'member') return i18n.t('org.members.roleMember')
  if (value === 'orgAdmin') return i18n.t('org.members.roleOrgAdmin')
  return typeof value === 'string' && value !== '' ? value : i18n.t('org.audit.unknown')
}

/** The readable text of an audit action (key "audit.{action}"); an action without a key renders its raw code. */
export function actionLabel(action: string, details: string | null): string {
  const key = `audit.${action}`
  if (!i18n.exists(key)) return action
  if (action !== 'org.member.role_changed') return i18n.t(key)
  let from: unknown = null
  let to: unknown = null
  try {
    const parsed: unknown = details === null ? null : JSON.parse(details)
    if (typeof parsed === 'object' && parsed !== null) {
      from = (parsed as Record<string, unknown>).from
      to = (parsed as Record<string, unknown>).to
    }
  } catch {
    // malformed details: placeholders below
  }
  return i18n.t(key, { from: roleLabel(from), to: roleLabel(to) })
}

/** The readable item type; an unknown type renders as its raw value. */
export function entityLabel(entityType: string): string {
  const known = AUDIT_ENTITY_TYPES.find((t) => t.value === entityType)
  return known === undefined ? entityType : i18n.t(known.labelKey)
}

/** Only the hash is ever shown (TA-9.4): its first 12 characters and an ellipsis; "—" when there is none. */
export function shortHash(hash: string | null): string {
  if (hash === null || hash === '') return i18n.t('org.audit.unknown')
  return hash.length > HASH_SHOWN ? `${hash.slice(0, HASH_SHOWN)}…` : hash
}

/** A count in the current locale. */
export function formatCount(n: number): string {
  return new Intl.NumberFormat(i18n.language).format(n)
}

/** The export file name by the server rule (ExportOrgAuditHandler): audit-{slug}-{from|start}_{to|today}.csv. */
export function auditFileName(slug: string, f: AuditFilter, now: Date): string {
  return `audit-${slug}-${f.from || 'start'}_${f.to || now.toISOString().slice(0, 10)}.csv`
}

/** The file name of a Content-Disposition header (`filename="x"` or `filename=x`); null when absent. */
export function fileNameFromDisposition(header: string | null): string | null {
  if (header === null) return null
  const m = header.match(/filename\s*=\s*(?:"([^"]*)"|([^;\s]+))/i)
  const name = m?.[1] ?? m?.[2] ?? ''
  return name === '' ? null : name
}

/** Counts the rows of a streamed CSV (header excluded) at byte level; see createCsvRowCounter. */
export interface CsvRowCounter {
  push(chunk: Uint8Array): void
  rows(): number
}

/**
 * Counts CSV rows while the bytes arrive: a quote byte (0x22) flips an in-quotes flag, a line feed (0x0A) outside quotes ends a
 * line. UTF-8 continuation bytes never equal either value, so no decoding is needed, and a quoted embedded newline is not a row.
 * rows() = lines - 1 (the header), at least 0.
 */
export function createCsvRowCounter(): CsvRowCounter {
  let inQuotes = false
  let lines = 0
  return {
    push(chunk: Uint8Array): void {
      for (const b of chunk) {
        if (b === 0x22) inQuotes = !inQuotes
        else if (b === 0x0a && !inQuotes) lines++
      }
    },
    rows(): number {
      return Math.max(0, lines - 1)
    },
  }
}
