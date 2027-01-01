import { useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import './memberStrings'
import { removeMember, updateMemberRole } from './orgMembersApi'
import type { MemberRole } from './orgMembersApi'
import { GENERAL_WORKSPACE_NAME, moveMemberToWorkspace } from './workspacesApi'
import type { WorkspaceRow } from './workspacesApi'
import { forgetWorkspaces } from './workspacesCache'

/** One table row. `userId` and `role` are null for an invite that has not been accepted. */
export interface MemberRow {
  key: string
  userId: string | null
  /** True for the signed-in caller's own row (an own role change also updates the remembered org). */
  self: boolean
  name: string | null
  email: string
  role: MemberRole | null
  status: 'active' | 'invited' | 'left' | 'expired'
  joinedAt: string | null
  lastActiveAt: string | null
  expiresAt: string | null
  /** #52 workspaceId; null = General (FR-043-2). */
  workspaceId: string | null
  /** True when the identity provider (SCIM) manages this member: shows a chip. */
  provisioned: boolean
}

interface OrgMembersTableProps {
  orgId: string
  rows: MemberRow[]
  onRowsChange: (rows: MemberRow[]) => void
  onSessionExpired: () => void
  onOwnRoleChange: (role: MemberRole) => void
  /** Workspace list (#68) or null when it could not be read: no workspace select then. */
  workspaces: WorkspaceRow[] | null
}

const CHIP: Record<MemberRow['status'], { cls: string; key: string }> = {
  active: { cls: 'chip chip-ok', key: 'org.members.statusActive' },
  invited: { cls: 'chip chip-warn', key: 'org.members.statusInvited' },
  left: { cls: 'chip chip-off', key: 'org.members.statusLeft' },
  expired: { cls: 'chip chip-off', key: 'org.members.statusExpired' },
}

function failureKey(kind: string): string {
  if (kind === 'lastAdmin') return 'org.members.lastAdmin'
  if (kind === 'notFound') return 'org.members.notFound'
  if (kind === 'forbidden') return 'org.members.noAccess'
  return 'org.members.failed'
}

function moveFailureKey(kind: string): string {
  if (kind === 'archived') return 'org.members.workspaceArchived'
  if (kind === 'notFound') return 'org.members.notFound'
  if (kind === 'forbidden') return 'org.members.noAccess'
  return 'org.members.failed'
}

function dateOrDash(iso: string | null): string {
  const text = iso === null ? '' : formatDate(iso)
  return text === '' ? i18n.t('org.members.unknown') : text
}

/**
 * T-040-02-02 (F-ENT-003, FR-040-3/4): the members table. Rows come from the parent (GET /orgs/{orgId}/members, #52), which reads them again after
 * a successful role change or remove; the role change and the remove flow work on any row. Role select and Remove exist on active rows only; invite rows have no
 * actions (no revoke route). T-043-01-03: an active row also has a workspace select (#68 options, #71 move; General = null). The server stays the authority: every failure shows its copy and leaves the row as it was.
 */
export default function OrgMembersTable({ orgId, rows, onRowsChange, onSessionExpired, onOwnRoleChange, workspaces }: OrgMembersTableProps): ReactElement {
  const [rowErrors, setRowErrors] = useState<Record<string, string>>({})
  const [busyKey, setBusyKey] = useState<string | null>(null)
  const busyRef = useRef(false)
  const [target, setTarget] = useState<MemberRow | null>(null)
  const [dialogError, setDialogError] = useState<string | null>(null)
  const [statusLine, setStatusLine] = useState<string | null>(null)
  const [pendingWs, setPendingWs] = useState<{ key: string; wsId: string } | null>(null)
  const options = (workspaces ?? []).filter((w) => w.status === 'active')
  const general = options.find((w) => w.name === GENERAL_WORKSPACE_NAME)
  const currentWorkspace = (r: MemberRow): string => (r.workspaceId !== null && options.some((w) => w.id === r.workspaceId) ? r.workspaceId : (general?.id ?? ''))

  const setRow = (key: string, patch: Partial<MemberRow>): void => {
    onRowsChange(rows.map((r) => (r.key === key ? { ...r, ...patch } : r)))
  }
  const setRowError = (key: string, message: string | null): void => {
    setRowErrors((c) => {
      const next = { ...c }
      if (message === null) delete next[key]
      else next[key] = message
      return next
    })
  }
  const displayName = (r: MemberRow): string => r.name ?? r.email

  async function changeRole(row: MemberRow, role: MemberRole): Promise<void> {
    if (busyRef.current || row.userId === null || role === row.role) return
    busyRef.current = true
    setBusyKey(row.key)
    setRowError(row.key, null)
    setStatusLine(null)
    const outcome = await updateMemberRole(orgId, row.userId, role)
    busyRef.current = false
    setBusyKey(null)
    if (outcome.kind === 'changed') {
      setRow(row.key, { role: outcome.role })
      if (row.self) onOwnRoleChange(outcome.role)
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else {
      setRowError(row.key, i18n.t(failureKey(outcome.kind)))
    }
  }

  async function moveWorkspace(row: MemberRow, wsId: string): Promise<void> {
    if (busyRef.current || row.userId === null || general === undefined || wsId === currentWorkspace(row)) return
    busyRef.current = true
    setBusyKey(row.key)
    setRowError(row.key, null)
    setStatusLine(null)
    setPendingWs({ key: row.key, wsId })
    const outcome = await moveMemberToWorkspace(orgId, wsId, row.userId)
    busyRef.current = false
    setBusyKey(null)
    setPendingWs(null)
    if (outcome.kind === 'moved') {
      forgetWorkspaces()
      setRow(row.key, { workspaceId: outcome.workspaceId === general.id ? null : outcome.workspaceId })
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else {
      if (outcome.kind === 'archived') forgetWorkspaces()
      setRowError(row.key, i18n.t(moveFailureKey(outcome.kind)))
    }
  }

  async function confirmRemove(): Promise<void> {
    if (target === null || target.userId === null) return
    setDialogError(null)
    const row = target
    const outcome = await removeMember(orgId, row.userId as string)
    if (outcome.kind === 'removed') {
      setRow(row.key, { status: 'left', role: null })
      setStatusLine(i18n.t('org.members.removed', { name: displayName(row), count: outcome.reHomedTransfers }))
      setTarget(null)
    } else if (outcome.kind === 'sessionExpired') {
      setTarget(null)
      onSessionExpired()
    } else {
      setDialogError(i18n.t(failureKey(outcome.kind)))
    }
  }

  return (
    <>
      <div className="og-members-scroll">
      <table className="og-members">
        <caption className="og-members-caption">{i18n.t('org.members.caption')}</caption>
        <thead>
          <tr>
            <th scope="col">{i18n.t('org.members.colName')}</th>
            <th scope="col">{i18n.t('org.members.colEmail')}</th>
            <th scope="col">{i18n.t('org.members.colRole')}</th>
            <th scope="col">{i18n.t('org.members.colStatus')}</th>
            <th scope="col">{i18n.t('org.members.colJoined')}</th>
            <th scope="col">{i18n.t('org.members.colLastActive')}</th>
            <th scope="col">{i18n.t('org.members.colWorkspace')}</th>
            <th scope="col">{i18n.t('org.members.colActions')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const chip = CHIP[r.status]
            const rowError = rowErrors[r.key]
            return (
              <tr key={r.key}>
                <td>{r.name ?? i18n.t('org.members.unknown')}</td>
                <td className="og-members-email">{r.email}</td>
                <td>
                  {r.status === 'active' && r.role !== null ? (
                    <select className="cc-input og-role-select" aria-label={i18n.t('org.members.roleFor', { email: r.email })} value={r.role}
                      disabled={busyKey === r.key} onChange={(e) => { void changeRole(r, e.target.value as MemberRole) }}>
                      <option value="member">{i18n.t('org.members.roleMember')}</option>
                      <option value="orgAdmin">{i18n.t('org.members.roleOrgAdmin')}</option>
                    </select>
                  ) : r.role !== null ? (
                    i18n.t(r.role === 'orgAdmin' ? 'org.members.roleOrgAdmin' : 'org.members.roleMember')
                  ) : (
                    i18n.t('org.members.unknown')
                  )}
                </td>
                <td>
                  <span className={chip.cls}>{i18n.t(chip.key)}</span>
                  {r.provisioned && <span className="chip" data-testid="og-member-provisioned">{i18n.t('org.members.provisioned')}</span>}
                  {r.status === 'invited' && r.expiresAt !== null && <div className="og-members-note">{i18n.t('org.members.expires', { date: dateOrDash(r.expiresAt) })}</div>}
                </td>
                <td>{dateOrDash(r.joinedAt)}</td>
                <td>{dateOrDash(r.lastActiveAt)}</td>
                <td>
                  {r.status === 'active' && r.userId !== null && general !== undefined ? (
                    <select className="cc-input og-role-select" aria-label={i18n.t('org.members.workspaceFor', { email: r.email })}
                      value={pendingWs !== null && pendingWs.key === r.key ? pendingWs.wsId : currentWorkspace(r)}
                      disabled={busyKey === r.key} onChange={(e) => { void moveWorkspace(r, e.target.value) }}>
                      {options.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
                    </select>
                  ) : i18n.t('org.members.unknown')}
                </td>
                <td>
                  {r.status === 'active' && r.userId !== null && (
                    <button type="button" className="btn-secondary" onClick={() => { setDialogError(null); setTarget(r) }}>{i18n.t('org.members.remove')}</button>
                  )}
                  {rowError !== undefined && <p className="og-row-error" role="alert">{rowError}</p>}
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
      </div>
      {statusLine !== null && <p className="og-members-note" role="status">{statusLine}</p>}
      {target !== null && (
        <ConfirmDialog titleId="og-remove-title" title={i18n.t('org.members.removeTitle', { name: displayName(target) })} error={dialogError}
          cancelLabel={i18n.t('org.members.cancel')} confirmLabel={i18n.t('org.members.removeConfirm')} busyLabel={i18n.t('org.members.removeBusy')}
          confirmClassName="pf-modal-confirm" onClose={() => setTarget(null)} onConfirm={confirmRemove}>
          <p className="pf-modal-copy">{i18n.t('org.members.removeCopy', { name: displayName(target) })}</p>
        </ConfirmDialog>
      )}
    </>
  )
}
