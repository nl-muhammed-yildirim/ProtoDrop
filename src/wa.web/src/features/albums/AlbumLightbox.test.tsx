// @vitest-environment jsdom
import { act, cleanup, createEvent, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { useState } from 'react'
import type { ReactElement } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { formatBytes } from '../../core/upload/formatBytes'
import AlbumLightbox, { wrapIndex } from './AlbumLightbox'
import * as albumItemUrl from './albumItemUrl'
import type { AlbumGridItem } from './publicAlbum'

vi.mock('./albumItemUrl', () => ({ fetchAlbumItemUrl: vi.fn() }))

const item = (id: string, over: Partial<AlbumGridItem> = {}): AlbumGridItem => ({
  id, name: `${id}.png`, contentType: 'image/png', sizeBytes: 2048, isCover: false, thumbUrl: null, ...over,
})
const fetchUrl = vi.mocked(albumItemUrl.fetchAlbumItemUrl)

function Harness({ items, onGated = () => undefined, onClose = () => undefined, start = 0 }: { items: AlbumGridItem[]; onGated?: () => void; onClose?: () => void; start?: number }): ReactElement {
  const [index, setIndex] = useState(start)
  return <AlbumLightbox linkId="abcd2345" items={items} index={index} onIndexChange={setIndex} onClose={onClose} onGated={onGated} />
}

beforeEach(() => {
  fetchUrl.mockReset()
  fetchUrl.mockImplementation((_link, id) => Promise.resolve({ kind: 'url', url: `https://blob.example/full/${id}`, expiresAt: Date.now() + 1_800_000 }))
})
afterEach(cleanup)

type Pt = [number, number]
function touch(el: Element, type: 'touchStart' | 'touchEnd', prop: 'touches' | 'changedTouches', pts: Pt[]): void {
  const ev = createEvent[type](el)
  Object.defineProperty(ev, prop, { value: pts.map(([clientX, clientY]) => ({ clientX, clientY })) })
  fireEvent(el, ev)
}
function swipe(el: Element, from: Pt, to: Pt): void {
  touch(el, 'touchStart', 'touches', [from])
  touch(el, 'touchEnd', 'changedTouches', [to])
}
const label = (): string | null => screen.getByRole('dialog').getAttribute('aria-label')

describe('wrapIndex (F-ALB-004: 1..N circular)', () => {
  it('wraps both ends', () => {
    expect(wrapIndex(0, 3)).toBe(0)
    expect(wrapIndex(3, 3)).toBe(0)
    expect(wrapIndex(-1, 3)).toBe(2)
  })
})

describe('AlbumLightbox (US-036-03)', () => {
  it('is a modal dialog that focuses the Close button', async () => {
    render(<Harness items={[item('a')]} />)
    const dialog = await screen.findByRole('dialog')
    expect(dialog.getAttribute('aria-modal')).toBe('true')
    expect(dialog.getAttribute('aria-label')).toBe('a.png')
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Close' }))
    await screen.findByRole('img')
  })

  it('shows a video inline with controls (AC-037-5)', async () => {
    const { container } = render(<Harness items={[item('v', { name: 'clip.mp4', contentType: 'video/mp4' })]} />)
    await waitFor(() => expect(container.querySelector('video')).not.toBeNull())
    const video = container.querySelector('video')!
    expect(video.hasAttribute('controls')).toBe(true)
    expect(video.hasAttribute('playsinline')).toBe(true)
    expect(video.getAttribute('src')).toBe('https://blob.example/full/v')
  })

  it('a PDF is a file card with name, size and a Download link, no preview (EC-036-1)', async () => {
    const { container } = render(<Harness items={[item('p', { name: 'plan.pdf', contentType: 'application/pdf' })]} />)
    const link = await screen.findByRole('link', { name: 'Download' })
    expect(link.getAttribute('href')).toBe('https://blob.example/full/p')
    expect(container.querySelector('.al-lb-file')).not.toBeNull()
    expect(container.querySelector('img')).toBeNull()
    expect(container.querySelector('video')).toBeNull()
  })

  it('the caption shows the name and the size', async () => {
    const { container } = render(<Harness items={[item('a')]} />)
    await screen.findByRole('img')
    expect(container.querySelector('.al-lb-name')?.textContent).toBe('a.png')
    expect(container.querySelector('.al-lb-size')?.textContent).toBe(formatBytes(2048))
  })

  it('an image that fails to load falls back to the file card', async () => {
    const { container } = render(<Harness items={[item('a')]} />)
    fireEvent.error(await screen.findByRole('img'))
    expect(container.querySelector('.al-lb-file')).not.toBeNull()
    expect(container.querySelector('img')).toBeNull()
  })

  it('a gated reply asks the page to gate again', async () => {
    fetchUrl.mockResolvedValue({ kind: 'gated' })
    const onGated = vi.fn()
    render(<Harness items={[item('a')]} onGated={onGated} />)
    await waitFor(() => expect(onGated).toHaveBeenCalledTimes(1))
  })

  it('an error shows the load-failed alert and navigation still works', async () => {
    fetchUrl.mockResolvedValueOnce({ kind: 'error' })
    render(<Harness items={[item('a'), item('b')]} />)
    expect((await screen.findByRole('alert')).textContent).toBe('Could not load this file.')
    fireEvent.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByRole('img')).toBeTruthy()
  })

  it('revisiting an item does not fetch its URL again', async () => {
    render(<Harness items={[item('a'), item('b')]} />)
    await screen.findByRole('img')
    fireEvent.click(screen.getByRole('button', { name: 'Next' }))
    await waitFor(() => expect(screen.getByRole('img').getAttribute('src')).toBe('https://blob.example/full/b'))
    fireEvent.click(screen.getByRole('button', { name: 'Previous' }))
    await waitFor(() => expect(screen.getByRole('img').getAttribute('src')).toBe('https://blob.example/full/a'))
    expect(fetchUrl).toHaveBeenCalledTimes(2)
  })

  it('a single item has no prev/next buttons', async () => {
    render(<Harness items={[item('a')]} />)
    await screen.findByRole('img')
    expect(screen.queryByRole('button', { name: 'Next' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Previous' })).toBeNull()
  })

  it('an arrow key on the video does not navigate', async () => {
    const { container } = render(<Harness items={[item('v', { contentType: 'video/mp4', name: 'v.mp4' }), item('b')]} />)
    await waitFor(() => expect(container.querySelector('video')).not.toBeNull())
    act(() => { fireEvent.keyDown(container.querySelector('video')!, { key: 'ArrowRight' }) })
    expect(screen.getByRole('dialog').getAttribute('aria-label')).toBe('v.mp4')
    act(() => { fireEvent.keyDown(window, { key: 'ArrowRight' }) })
    expect(screen.getByRole('dialog').getAttribute('aria-label')).toBe('b.png')
  })
})

describe('AlbumLightbox gestures (US-037-02)', () => {
  it('a swipe left shows the next item, and from the last the first (AC-037-2)', async () => {
    render(<Harness items={[item('a'), item('b')]} />)
    swipe(await screen.findByRole('img'), [300, 200], [150, 210])
    expect(label()).toBe('b.png')
    swipe(screen.getByRole('dialog'), [300, 200], [150, 210])
    expect(label()).toBe('a.png')
  })

  it('a swipe right shows the previous item, from the first the last', async () => {
    render(<Harness items={[item('a'), item('b'), item('c')]} />)
    await screen.findByRole('img')
    swipe(screen.getByRole('dialog'), [100, 200], [250, 190])
    expect(label()).toBe('c.png')
  })

  it('a swipe up closes the lightbox', async () => {
    const onClose = vi.fn()
    render(<Harness items={[item('a'), item('b')]} onClose={onClose} />)
    await screen.findByRole('img')
    swipe(screen.getByRole('dialog'), [100, 400], [105, 200])
    expect(onClose).toHaveBeenCalledTimes(1)
  })

  it('a swipe down, a short move or a two-finger pinch does nothing (EC-037-3)', async () => {
    const onClose = vi.fn()
    render(<Harness items={[item('a'), item('b')]} onClose={onClose} />)
    await screen.findByRole('img')
    const dialog = screen.getByRole('dialog')
    swipe(dialog, [100, 200], [100, 400])
    swipe(dialog, [100, 200], [60, 200])
    touch(dialog, 'touchStart', 'touches', [[100, 200]])
    touch(dialog, 'touchStart', 'touches', [[100, 200], [200, 200]])
    touch(dialog, 'touchEnd', 'changedTouches', [[0, 200]])
    expect(label()).toBe('a.png')
    expect(onClose).not.toHaveBeenCalled()
  })

  it('no swipe while the page is pinch-zoomed (EC-037-3)', async () => {
    Object.defineProperty(window, 'visualViewport', { value: { scale: 2 }, configurable: true })
    try {
      render(<Harness items={[item('a'), item('b')]} />)
      await screen.findByRole('img')
      swipe(screen.getByRole('dialog'), [300, 200], [150, 200])
      expect(label()).toBe('a.png')
    } finally {
      delete (window as { visualViewport?: unknown }).visualViewport
    }
  })

  it('a swipe that starts on the video does not navigate', async () => {
    const { container } = render(<Harness items={[item('v', { contentType: 'video/mp4', name: 'v.mp4' }), item('b')]} />)
    await waitFor(() => expect(container.querySelector('video')).not.toBeNull())
    swipe(container.querySelector('video')!, [300, 200], [150, 200])
    expect(label()).toBe('v.mp4')
  })

  it('a single item: a sideways swipe does nothing, a swipe up still closes', async () => {
    const onClose = vi.fn()
    render(<Harness items={[item('a')]} onClose={onClose} />)
    await screen.findByRole('img')
    const dialog = screen.getByRole('dialog')
    swipe(dialog, [300, 200], [150, 200])
    expect(label()).toBe('a.png')
    expect(onClose).not.toHaveBeenCalled()
    swipe(dialog, [100, 400], [100, 200])
    expect(onClose).toHaveBeenCalledTimes(1)
  })
})
