import { describe, expect, it } from 'vitest'

import type { FlagRowDto } from './adminData'
import { flagDomId, flagEffect } from './flagEffect'

// T-069-03-02 (AC-069-3.2): the effect line of a flag draft. Tests run in en.
function row(key: string, type: 'int' | 'bool', value: string): FlagRowDto {
  return { key, value, updatedAt: '2026-11-01T00:00:00Z', type, planDefault: null, overridden: false, description: null }
}

const INVALID = 'Not a valid value for this field. Saving will be rejected and the current value stays.'

describe('flagEffect (AC-069-3.2)', () => {
  it('Bytes_ShowHumanSizeAndCurrent', () => {
    const r = row('limits.free.maxTransferSize', 'int', '10737418240')
    expect(flagEffect(r, '5368709120')).toBe('After saving: 5 GB (now 10 GB).')
    expect(flagEffect(r, '10737418240')).toBe('Now: 10 GB.')
  })

  it('Days_Pluralise', () => {
    expect(flagEffect(row('limits.free.retentionDays', 'int', '7'), '1')).toBe('After saving: 1 day (now 7 days).')
  })

  it('CountsAndUnlimited', () => {
    expect(flagEffect(row('limits.pro.maxDownloads', 'int', '10'), '-1')).toBe('After saving: Unlimited (now 10).')
    expect(flagEffect(row('limits.business.maxEmails', 'int', '500'), '1000')).toBe('After saving: 1,000 (now 500).')
  })

  it('InvalidInt_ShowsRejection', () => {
    const r = row('limits.free.maxDownloads', 'int', '10')
    expect(flagEffect(r, 'abc')).toBe(INVALID)
    expect(flagEffect(r, '1.5')).toBe(INVALID)
  })

  it('InvalidInt_ServerRejectedValues_ShowRejection', () => {
    expect(flagEffect(row('limits.free.maxTransferSize', 'int', '10737418240'), '-1')).toBe(INVALID)
    expect(flagEffect(row('limits.free.maxEmails', 'int', '500'), '0')).toBe(INVALID)
    expect(flagEffect(row('limits.free.maxDownloads', 'int', '10'), '0')).toBe(INVALID)
    expect(flagEffect(row('limits.free.retentionDays', 'int', '7'), '-5')).toBe(INVALID)
  })

  it('Unlimited_StaysValid_OnMaxDownloadsAndActiveTransfersMax', () => {
    expect(flagEffect(row('limits.free.maxDownloads', 'int', '10'), '-1')).toBe('After saving: Unlimited (now 10).')
    expect(flagEffect(row('limits.free.activeTransfersMax', 'int', '3'), '-1')).toBe('After saving: Unlimited (now 3).')
  })

  it('Bool_ShowsOnOff', () => {
    expect(flagEffect(row('feature.collect', 'bool', 'false'), 'true')).toBe('After saving: On (now Off).')
  })

  it('RawValue_VerbatimNoHtmlEscaping', () => {
    expect(flagEffect(row('feature.ads', 'bool', '{"enabled":false}'), '{"enabled":false}')).toBe('Now: {"enabled":false}.')
  })

  it('FlagDomId_ReplacesDots', () => {
    expect(flagDomId('limits.free.maxTransferSize')).toBe('ad-fl-limits-free-maxTransferSize')
  })
})
