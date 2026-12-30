import { describe, expect, it } from 'vitest'

import type { PlanCatalogLimitsDto } from '../billing/planCatalog'
import {
  GIB, fieldText, inheritedText, overrideCount, overrideSummary, parseFields, readOverrides, sendsDisabled,
} from './workspaceLimits'
import type { LimitsOverrides, OverrideKey } from './workspaceLimits'

const texts = (over: Partial<Record<OverrideKey, string>> = {}): Record<OverrideKey, string> => ({
  maxTransferSize: '', maxZipSize: '', retentionDays: '', storageQuota: '', activeTransfersMax: '', ...over,
})

const limits: PlanCatalogLimitsDto = {
  maxTransferSize: 10 * GIB, maxSingleFile: GIB, storageQuota: 100 * GIB, retentionDays: 30, maxDownloads: null, maxEmails: 5, activeTransfersMax: 25,
}

describe('readOverrides', () => {
  it('absent is {}', () => expect(readOverrides(undefined)).toEqual({}))
  it('valid object', () => expect(readOverrides({ storageQuota: 0, retentionDays: 3 })).toEqual({ storageQuota: 0, retentionDays: 3 }))
  it('unknown key is null', () => expect(readOverrides({ diskSpace: 1 })).toBeNull())
  it('string value is null', () => expect(readOverrides({ storageQuota: '1' })).toBeNull())
  it('array, null and fraction are null', () => {
    expect(readOverrides([1])).toBeNull()
    expect(readOverrides(null)).toBeNull()
    expect(readOverrides({ retentionDays: 1.5 })).toBeNull()
  })
})

describe('count and sends disabled', () => {
  it('counts present keys', () => expect(overrideCount({ storageQuota: 1, retentionDays: 2 })).toBe(2))
  it('0 disables sends, others do not', () => {
    expect(sendsDisabled({ storageQuota: 0 })).toBe(true)
    expect(sendsDisabled({ storageQuota: 1, activeTransfersMax: -1 })).toBe(false)
    expect(sendsDisabled({})).toBe(false)
  })
})

describe('parseFields', () => {
  it('blank fields are omitted', () => expect(parseFields(texts(), {})).toEqual({ overrides: {} }))
  it('an unedited field keeps the exact stored value', () => {
    const initial: LimitsOverrides = { storageQuota: 52428800 }
    expect(parseFields(texts({ storageQuota: fieldText('storageQuota', 52428800) }), initial)).toEqual({ overrides: { storageQuota: 52428800 } })
  })
  it('GB accepts decimals and a comma', () => {
    expect(parseFields(texts({ storageQuota: '1' }), {})).toEqual({ overrides: { storageQuota: GIB } })
    expect(parseFields(texts({ maxTransferSize: '0,5' }), {})).toEqual({ overrides: { maxTransferSize: GIB / 2 } })
  })
  it('days and count', () => {
    expect(parseFields(texts({ retentionDays: '7', activeTransfersMax: '-1' }), {})).toEqual({ overrides: { retentionDays: 7, activeTransfersMax: -1 } })
  })
  it('negative, fractional and non-numbers are invalid', () => {
    expect(parseFields(texts({ storageQuota: '-1' }), {})).toEqual({ invalid: ['storageQuota'] })
    expect(parseFields(texts({ retentionDays: '-1' }), {})).toEqual({ invalid: ['retentionDays'] })
    expect(parseFields(texts({ retentionDays: '1.5', maxZipSize: 'abc' }), {})).toEqual({ invalid: ['maxZipSize', 'retentionDays'] })
    expect(parseFields(texts({ activeTransfersMax: '-2' }), {})).toEqual({ invalid: ['activeTransfersMax'] })
  })
})

describe('inheritedText', () => {
  it('shows the plan value', () => {
    expect(inheritedText('storageQuota', limits)).toBe('inherited: 100 GB')
    expect(inheritedText('retentionDays', limits)).toBe('inherited: 30 days')
    expect(inheritedText('activeTransfersMax', limits)).toBe('inherited: 25')
  })
  it('unlimited active transfers', () => {
    expect(inheritedText('activeTransfersMax', { ...limits, activeTransfersMax: null })).toBe('inherited: unlimited')
  })
  it('no number without a catalogue or for the ZIP size', () => {
    expect(inheritedText('storageQuota', null)).toBe('inherited')
    expect(inheritedText('maxZipSize', limits)).toBe('inherited')
  })
})

describe('overrideSummary', () => {
  it('lists present overrides in key order', () => {
    expect(overrideSummary({ storageQuota: GIB, retentionDays: 3, activeTransfersMax: -1 })).toBe('Retention 3 days · Storage quota 1 GB · Active transfers unlimited')
  })
})
