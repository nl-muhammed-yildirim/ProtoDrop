// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { describe, expect, it } from 'vitest'

import { formatDate } from '../../core/i18n/format'
import CollectionRequest from './CollectionRequest'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

type Props = Parameters<typeof CollectionRequest>[0]

function render(props: Props): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(CollectionRequest, props)) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

const base: Props = { collectorName: 'Ana', title: 'Client onboarding', description: 'Send the signed form', dueAt: '2026-12-05T22:59:59.999Z', titleAs: 'h1' }

describe('CollectionRequest (US-068-01)', () => {
  it('shows who asks, title, description and due date', () => {
    const { host, cleanup } = render(base)
    try {
      expect(host.querySelector('.cp-asks')!.textContent).toBe('Ana asks for files')
      expect(host.querySelector('h1.cp-heading')!.textContent).toBe('Client onboarding')
      expect(host.querySelector('.cp-description')!.textContent).toBe('Send the signed form')
      expect(host.querySelector('.cp-due')!.textContent).toBe(`Due ${formatDate(base.dueAt!, { weekday: 'long', month: 'long' })}`)
    } finally { cleanup() }
    const again = render({ ...base, titleAs: 'h3' })
    try {
      expect(again.host.querySelector('h3.cp-heading')).not.toBeNull()
      expect(again.host.querySelector('h1')).toBeNull()
    } finally { again.cleanup() }
  })

  it('lateUntil -> the late line with the long date; not passed or null -> no element (US-068-04)', () => {
    const iso = '2026-12-08T23:59:59.999Z'
    const { host, cleanup } = render({ ...base, lateUntil: iso })
    try {
      expect(host.querySelector('.cp-late')!.textContent).toBe(`Late files are accepted until ${formatDate(iso, { month: 'long' })}.`)
    } finally { cleanup() }
    const none = render(base)
    const nul = render({ ...base, lateUntil: null })
    try {
      expect(none.host.querySelector('.cp-late')).toBeNull()
      expect(nul.host.querySelector('.cp-late')).toBeNull()
    } finally { none.cleanup(); nul.cleanup() }
  })

  it('no name -> neutral line; no description or due date -> no element', () => {
    const { host, cleanup } = render({ ...base, collectorName: null, description: null, dueAt: null })
    try {
      expect(host.querySelector('.cp-asks')!.textContent).toBe('You have been asked to send files')
      expect(host.querySelector('.cp-description')).toBeNull()
      expect(host.querySelector('.cp-due')).toBeNull()
    } finally { cleanup() }
  })

  it('empty title -> muted placeholder; without a placeholder prop no heading is rendered', () => {
    const { host, cleanup } = render({ ...base, title: '', titlePlaceholder: 'Your title appears here' })
    try {
      const heading = host.querySelector('.cp-heading')!
      expect(heading.textContent).toBe('Your title appears here')
      expect(heading.classList.contains('is-empty')).toBe(true)
    } finally { cleanup() }
    const bare = render({ ...base, title: '' })
    try {
      expect(bare.host.querySelector('.cp-heading')).toBeNull()
    } finally { bare.cleanup() }
  })
})
