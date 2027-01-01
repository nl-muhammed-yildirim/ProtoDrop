import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import {
  AUDIT_ACTIONS, AUDIT_EXPORT_MAX_ROWS, EMPTY_FILTER, actionLabel, auditFileName, auditQuery, createCsvRowCounter, entityLabel,
  fileNameFromDisposition, filterRangeValid, isFiltered, shortHash,
} from './auditLog'

const enc = new TextEncoder()

describe('auditQuery / filter', () => {
  it('omits empty values and trims', () => {
    expect(auditQuery(EMPTY_FILTER, null)).toBe('')
    expect(auditQuery({ ...EMPTY_FILTER, actor: '  ann@x.nl ', action: '   ' }, null)).toBe('actor=ann%40x.nl')
  })

  it('date and action filter, cursor last', () => {
    const f = { ...EMPTY_FILTER, action: 'org.member.role_changed', from: '2026-03-01', to: '2026-03-31' }
    expect(auditQuery(f, null)).toBe('action=org.member.role_changed&from=2026-03-01&to=2026-03-31')
    expect(auditQuery(f, 'c1')).toBe('action=org.member.role_changed&from=2026-03-01&to=2026-03-31&cursor=c1')
  })

  it('sends system and scim person values as given (EC-040-3)', () => {
    expect(auditQuery({ ...EMPTY_FILTER, actor: 'scim:acme' }, null)).toBe('actor=scim%3Aacme')
    expect(auditQuery({ ...EMPTY_FILTER, actor: 'system' }, null)).toBe('actor=system')
  })

  it('range is invalid only when from is after to', () => {
    expect(filterRangeValid({ ...EMPTY_FILTER, from: '2026-03-02', to: '2026-03-01' })).toBe(false)
    expect(filterRangeValid({ ...EMPTY_FILTER, from: '2026-03-01', to: '2026-03-01' })).toBe(true)
    expect(filterRangeValid({ ...EMPTY_FILTER, from: '2026-03-02' })).toBe(true)
  })

  it('isFiltered', () => {
    expect(isFiltered(EMPTY_FILTER)).toBe(false)
    expect(isFiltered({ ...EMPTY_FILTER, to: '2026-03-01' })).toBe(true)
  })

  it('the export row limit mirrors the server', () => {
    expect(AUDIT_EXPORT_MAX_ROWS).toBe(10000)
  })
})

describe('labels', () => {
  it('role change interpolates the roles', () => {
    expect(actionLabel('org.member.role_changed', JSON.stringify({ from: 'member', to: 'orgAdmin' })))
      .toBe('Member role changed — Member → Organization admin')
  })

  it('bad or missing details give placeholders and do not throw', () => {
    expect(actionLabel('org.member.role_changed', '{not json')).toBe('Member role changed — — → —')
    expect(actionLabel('org.member.role_changed', null)).toBe('Member role changed — — → —')
  })

  it('plain action label', () => {
    expect(actionLabel('org.created', null)).toBe('Organization created')
  })

  it('scim.user_synced is a known action with the scim_user entity type', () => {
    expect(AUDIT_ACTIONS).toContain('scim.user_synced')
    expect(actionLabel('scim.user_synced', null)).toBe('SCIM user synced')
    expect(entityLabel('scim_user')).toBe('SCIM user')
  })

  it('scim.group_synced is a known action with the scim_group entity type', () => {
    expect(AUDIT_ACTIONS).toContain('scim.group_synced')
    expect(actionLabel('scim.group_synced', null)).toBe('SCIM group synced')
    expect(entityLabel('scim_group')).toBe('SCIM group')
  })

  it('org.updated is a known action and is labelled in en and de', async () => {
    expect(AUDIT_ACTIONS).toContain('org.updated')
    expect(actionLabel('org.updated', null)).toBe('Organization updated')
    await i18n.changeLanguage('de')
    try {
      expect(actionLabel('org.updated', null)).toBe('Organisation aktualisiert')
    } finally { await i18n.changeLanguage('en') }
  })

  it('workspace action labels', () => {
    expect(actionLabel('workspace.created', null)).toBe('Workspace created')
    expect(actionLabel('workspace.updated', null)).toBe('Workspace updated')
    expect(actionLabel('workspace.archived', null)).toBe('Workspace archived')
    expect(actionLabel('workspace.member_changed', null)).toBe('Member moved to another workspace')
  })

  it('an unknown action renders its raw code without a missingKey event', () => {
    const seen: string[] = []
    const on = (_l: readonly string[], _n: string, key: string): void => { seen.push(key) }
    i18n.on('missingKey', on)
    try {
      expect(actionLabel('scim.token_rotated', null)).toBe('scim.token_rotated')
    } finally { i18n.off('missingKey', on) }
    expect(seen).toEqual([])
  })

  it('entity and hash', () => {
    expect(entityLabel('org_member')).toBe('Member')
    expect(entityLabel('workspace')).toBe('Workspace')
    expect(entityLabel('sso_config')).toBe('sso_config')
    expect(shortHash(null)).toBe('—')
    expect(shortHash('0123456789abcdef0123')).toBe('0123456789ab…')
    expect(shortHash('abc')).toBe('abc')
  })
})

describe('file name', () => {
  const now = new Date('2026-04-05T10:00:00Z')

  it('with and without dates', () => {
    expect(auditFileName('acme', EMPTY_FILTER, now)).toBe('audit-acme-start_2026-04-05.csv')
    expect(auditFileName('acme', { ...EMPTY_FILTER, from: '2026-03-01', to: '2026-03-31' }, now)).toBe('audit-acme-2026-03-01_2026-03-31.csv')
  })

  it('reads Content-Disposition', () => {
    expect(fileNameFromDisposition('attachment; filename="audit-a.csv"; filename*=UTF-8\'\'x')).toBe('audit-a.csv')
    expect(fileNameFromDisposition('attachment; filename=audit-b.csv')).toBe('audit-b.csv')
    expect(fileNameFromDisposition('attachment')).toBeNull()
    expect(fileNameFromDisposition(null)).toBeNull()
  })
})

describe('createCsvRowCounter', () => {
  const body = enc.encode('\uFEFFid,action\r\n1,a\r\n2,b\r\n3,c\r\n')

  it('counts rows without the header, split at every byte', () => {
    for (let cut = 0; cut <= body.length; cut++) {
      const c = createCsvRowCounter()
      c.push(body.slice(0, cut))
      c.push(body.slice(cut))
      expect(c.rows(), `cut ${cut}`).toBe(3)
    }
  })

  it('a quoted embedded LF and doubled quotes count once', () => {
    const c = createCsvRowCounter()
    c.push(enc.encode('id,details\r\n1,"line one\nline ""two"""\r\n'))
    expect(c.rows()).toBe(1)
  })

  it('BOM and header only is 0 rows', () => {
    const c = createCsvRowCounter()
    c.push(enc.encode('\uFEFFid,action\r\n'))
    expect(c.rows()).toBe(0)
    expect(createCsvRowCounter().rows()).toBe(0)
  })
})
