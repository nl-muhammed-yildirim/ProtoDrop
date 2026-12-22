// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import AlbumUploader from './AlbumUploader'
import type { ContributionOutcome } from './contribution'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const LIMITS = { maxTransferSize: 100, maxSingleFile: 100, retentionDays: 0 }

function render(onSend: () => Promise<ContributionOutcome>, cap?: { maxSizeBytes: number; usedBytes: number }): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(AlbumUploader, { limits: LIMITS, cap, onSend })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

const stage = (size = 1, done = true): void => {
  act(() => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size, file: new File(['a'], 'a.txt') }])
    if (done) useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
  })
}
const button = (host: HTMLElement): HTMLButtonElement => host.querySelector('button.cp-submit') as HTMLButtonElement
const send = async (host: HTMLElement): Promise<void> => { await act(async () => { button(host).click() }) }

afterEach(() => { useUploadEngine.getState().reset(); vi.unstubAllGlobals() })

describe('AlbumUploader (US-036-01)', () => {
  it('empties the store on mount; Send needs a file', () => {
    useUploadEngine.getState().addFiles([{ name: 'landing.txt', size: 1, file: new File(['a'], 'landing.txt') }])
    const { host, cleanup } = render(async () => ({ kind: 'error' }))
    expect(useUploadEngine.getState().files).toHaveLength(0)
    expect(button(host).disabled).toBe(true)
    cleanup()
  })

  it('after success the list is empty, the count is announced and the form stays usable', async () => {
    const { host, cleanup } = render(async () => ({ kind: 'added', count: 2 }))
    stage()
    await send(host)
    expect(useUploadEngine.getState().files).toHaveLength(0)
    expect(host.querySelector('.al-added')!.textContent).toBe('2 files added')
    stage()
    expect(button(host).disabled).toBe(false)
    expect(host.querySelector('.al-added')!.textContent).toBe('')
    cleanup()
  })

  it('a file over the plan limit blocks Send and says why', () => {
    const { host, cleanup } = render(async () => ({ kind: 'error' }))
    stage(101, false)
    expect(host.querySelector('.sl-limit-msg')).not.toBeNull()
    expect(button(host).disabled).toBe(true)
    cleanup()
  })

  it('over the album cap blocks Send and says the cap (AC-034-4)', () => {
    const { host, cleanup } = render(async () => ({ kind: 'error' }), { maxSizeBytes: 10, usedBytes: 9 })
    stage(2, false)
    expect(host.querySelector('.sl-limit-msg')!.textContent).toContain('can hold at most')
    expect(button(host).disabled).toBe(true)
    cleanup()
  })

  it('exactly at the album cap shows no message', () => {
    const { host, cleanup } = render(async () => ({ kind: 'error' }), { maxSizeBytes: 10, usedBytes: 9 })
    stage(1, false)
    expect(host.querySelector('.sl-limit-msg')).toBeNull()
    cleanup()
  })

  it('the plan message wins over the cap message', () => {
    const { host, cleanup } = render(async () => ({ kind: 'error' }), { maxSizeBytes: 10, usedBytes: 9 })
    stage(101, false)
    expect(host.querySelector('.sl-limit-msg')!.textContent).not.toContain('can hold at most')
    cleanup()
  })

  it.each([
    [{ kind: 'tooLarge', details: 'This album can hold at most 10 MB.' }, 'This album can hold at most 10 MB.'],
    [{ kind: 'storageFull' }, 'This album cannot take more files right now.'],
    [{ kind: 'error' }, 'Something went wrong. Try again.'],
  ] as const)('%o shows its line and keeps the files', async (outcome, text) => {
    const { host, cleanup } = render(async () => outcome)
    stage()
    await send(host)
    expect(host.querySelector('.cp-problem')!.textContent).toBe(text)
    expect(useUploadEngine.getState().files).toHaveLength(1)
    cleanup()
  })
})
