import { formatBytes } from './formatBytes'
import i18n from '../i18n/init'

/**
 * Effective plan limits the client pre-checks against (T-001-04).
 *
 * The server re-check at draft creation (T-001-05) is the rule; this module is the
 * UX pre-flight's source. `PlanLimits` is the subset of the C# `LimitsRecord`
 * (TA-3.4, same camelCase keys) that FR-001-3 needs. Guests are evaluated against
 * the Free plan by default (US-001-03), so the module defaults to Free — callers
 * never hardcode a limit; `setPlanLimits()` swaps in a real per-user source when
 * T-001-05 wires one, and this single home is where that value lives meanwhile.
 */

export interface PlanLimits {
  /** MAX_TRANSFER_SIZE, bytes (LimitsRecord.maxTransferSize). */
  maxTransferSize: number
  /** MAX_SINGLE_FILE, bytes (LimitsRecord.maxSingleFile). */
  maxSingleFile: number
  /** RETENTION_DAYS, days a transfer stays available (LimitsRecord.retentionDays). */
  retentionDays: number
}

/** Free-plan seed (Part 2 / LimitsRecord): guests resolve to "free" by default. */
const FREE_LIMITS: PlanLimits = {
  // D-06 default-accepted (Open-Decisions Part 1) — mirrors the seeded LimitsJson.
  maxTransferSize: 5368709120, // MAX_TRANSFER_SIZE free (TA-3.4 Part 2).
  maxSingleFile: 5368709120,   // MAX_SINGLE_FILE free (= transfer size for all plans).
  retentionDays: 7,            // RETENTION_DAYS free (Open-Decisions Part 2); guest default, EC-062-1.2.
}

/** The Free-plan limits plus the lifecycle constants the landing page describes (T-062-02-01). */
export interface GuestLimits extends PlanLimits {
  /** GRACE_DAYS, days the files stay in storage after the link closes (Open-Decisions Part 2). */
  graceDays: number
  /** MAX_DOWNLOADS, total downloads before the link closes early (LimitsRecord.maxDownloads). */
  maxDownloads: number
  /** MAX_ZIP_SIZE, largest "Download all" zip in bytes (LimitsRecord.maxZipSize). */
  maxZipSize: number
}

/** Guest lifecycle seed: Free plan plus GRACE_DAYS / MAX_DOWNLOADS / MAX_ZIP_SIZE free (Part 2 rows 53-56). */
const GUEST_LIMITS: GuestLimits = {
  ...FREE_LIMITS,
  graceDays: 3,
  maxDownloads: 100,
  maxZipSize: 4294967296,
}

/** Limits that hold for every visitor without an account; the landing lifecycle copy reads only this. */
export function getGuestLimits(): GuestLimits {
  return GUEST_LIMITS
}

let limits = FREE_LIMITS

/** Swap the effective limits in place (tests; T-001-05's real wiring). */
export function setPlanLimits(next: PlanLimits): void {
  limits = next
}

/** MAX_EMAILS Free: recipients per transfer (Open-Decisions Part 2); the seed until the plan read supplies a value. */
const FREE_MAX_EMAILS = 20

let maxEmails = FREE_MAX_EMAILS

/** T-040-04-02 (D4): limits of the org plan while a member sends from the workspace; null = personal values apply. */
let workspaceOverlay: { limits: PlanLimits; maxEmails: number } | null = null

/** Sets (or clears with null) the workspace plan overlay that `getPlanLimits` / `getMaxEmails` prefer over the personal values. */
export function setWorkspaceLimits(next: { limits: PlanLimits; maxEmails: number } | null): void {
  workspaceOverlay = next
}

/** Recipients one transfer may name on the current plan (AC-064-2.3); Free value until the plan read says otherwise. */
export function getMaxEmails(): number {
  return workspaceOverlay?.maxEmails ?? maxEmails
}

/** The personal plan's recipient cap, ignoring the workspace overlay (re-send screen with personal send on). */
export function getPersonalMaxEmails(): number {
  return maxEmails
}

/** Swap the recipient cap in place (plan read; tests). */
export function setMaxEmails(next: number): void {
  maxEmails = next
}

/** Restore the Free guest defaults (test cleanup). */
export function resetPlanLimits(): void {
  limits = FREE_LIMITS
  maxEmails = FREE_MAX_EMAILS
  workspaceOverlay = null
}

/** The limits in force for the next send: the workspace plan while an org attribution applies, else the personal plan. */
export function getPlanLimits(): PlanLimits {
  return workspaceOverlay?.limits ?? limits
}

/** Structural shape so this module does not import the UploadEngine store. */
type Sizable = { readonly id: string; readonly size: number }

export interface LimitCheckResult {
  /** Total staged bytes exceed maxTransferSize. */
  overTotal: boolean
  /** Ids of staged rows whose own size exceeds maxSingleFile (marked). */
  overFileIds: Set<string>
}

/**
 * Pure arithmetic on staged sizes — no file contents read, so it stays fast on
 * mobile (TA-8.3). Re-run after every staging change; the result drives both the
 * message under the total line and the per-file row marking.
 */
export function checkLimits(files: readonly Sizable[], plan: PlanLimits): LimitCheckResult {
  let total = 0
  const overFileIds = new Set<string>()
  for (const f of files) {
    total += f.size
    if (f.size > plan.maxSingleFile) overFileIds.add(f.id)
  }
  return { overTotal: total > plan.maxTransferSize, overFileIds }
}

/** Copy for the line under the total; names the exact limit via formatBytes(). */
export function limitMessage(files: readonly Sizable[], result: LimitCheckResult, plan: PlanLimits): string | null {
  const n = result.overFileIds.size
  if (n > 0) {
    // A marked file also pushes the total over; per-file is the actionable one —
    // removing the marked rows clears both, so this takes precedence.
    const limit = formatBytes(plan.maxSingleFile)
    return n === 1
      ? i18n.t('landing.staging.perFileLimitSingle', { limit })
      : i18n.t('landing.staging.perFileLimitMany', { count: n, limit })
  }
  if (result.overTotal) {
    const total = formatBytes(files.reduce((sum, f) => sum + f.size, 0))
    return i18n.t('landing.staging.totalLimit', { total, limit: formatBytes(plan.maxTransferSize) })
  }
  return null
}
