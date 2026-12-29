import i18n from '../../core/i18n/init'
import { formatBytesShort } from '../../core/upload/formatBytes'
import { meterState } from '../billing/planUsage'
import type { MeterState } from '../billing/planUsage'
import './workspaceListStrings'
import type { WorkspaceRow } from './workspacesApi'

/** T-043-01-02 (US-043-04): "412 GB / 100 GB"; without a computed allowance, the used size only. */
export function storageText(row: WorkspaceRow): string {
  if (row.storageAllowedBytes === null) return formatBytesShort(row.storageBytes)
  return i18n.t('org.workspaces.usedOf', { used: formatBytesShort(row.storageBytes), allowed: formatBytesShort(row.storageAllowedBytes) })
}

/** "3 / 5"; no cap reads "3 / unlimited". */
export function activeText(row: WorkspaceRow): string {
  const allowed = row.activeTransfersAllowed === null ? i18n.t('org.workspaces.unlimited') : String(row.activeTransfersAllowed)
  return i18n.t('org.workspaces.usedOf', { used: String(row.activeTransfers), allowed })
}

/** The 30-day sent line; zero sends reads "No sends yet". */
export function sentText(row: WorkspaceRow): string {
  if (row.sentCount30d === 0) return i18n.t('org.workspaces.noSends')
  return i18n.t('org.workspaces.sent', { size: formatBytesShort(row.sentBytes30d), count: row.sentCount30d })
}

/** Meter state of the storage meter; no allowance = unlimited look (no fill). */
export function storageMeter(row: WorkspaceRow): MeterState {
  return meterState(row.storageBytes, row.storageAllowedBytes)
}

/** Meter state of the active-transfers meter. */
export function activeMeter(row: WorkspaceRow): MeterState {
  return meterState(row.activeTransfers, row.activeTransfersAllowed)
}
