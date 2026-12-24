// @vitest-environment jsdom
import { cleanup, createEvent, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import AlbumGrid from './AlbumGrid'
import * as albumItemUrl from './albumItemUrl'
import * as publicAlbum from './publicAlbum'
import type { AlbumGridItem, AlbumItemsOutcome } from './publicAlbum'

vi.mock('./publicAlbum', () => ({ fetchAlbumItems: vi.fn() }))
vi.mock('./albumItemUrl', () => ({ fetchAlbumItemUrl: vi.fn() }))

const item = (id: string, over: Partial<AlbumGridItem> = {}): AlbumGridItem => ({
  id, name: `${id}.png`, contentType: 'image/png', sizeBytes: 1, isCover: false, thumbUrl: `https://blob.example/${id}`, ...over,
})
const page = (items: AlbumGridItem[], nextCursor: string | null = null): AlbumItemsOutcome => ({ kind: 'page', items, nextCursor })
const fetchItems = vi.mocked(publicAlbum.fetchAlbumItems)
const fetchUrl = vi.mocked(albumItemUrl.fetchAlbumItemUrl)

beforeEach(() => {
  fetchItems.mockReset()
  fetchUrl.mockReset()
  fetchUrl.mockImplementation((_link, id) => Promise.resolve({ kind: 'url', url: `https://blob.example/full/${id}`, expiresAt: Date.now() + 1_800_000 }))
})
afterEach(cleanup)

describe('AlbumGrid (US-036-02)', () => {
  it('shows the cover first with the chip, then the rest in order (AC1)', async () => {
    fetchItems.mockResolvedValue(page([item('c', { isCover: true }), item('a'), item('b')]))
    const { container } = render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    await screen.findAllByRole('img')
    expect(Array.from(container.querySelectorAll('li img')).map((i) => i.getAttribute('src'))).toEqual(
      ['https://blob.example/c', 'https://blob.example/a', 'https://blob.example/b'])
    expect(screen.getAllByText('Cover')).toHaveLength(1)
    expect(container.querySelector('li:first-child .al-cover-chip')).not.toBeNull()
    expect(screen.queryByText('a.png')).toBeNull() // a thumbnail has no caption
  })

  it('an empty album says No photos yet (AC2)', async () => {
    fetchItems.mockResolvedValue(page([]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    expect(await screen.findByText('No photos yet.')).toBeTruthy()
  })

  it('a PDF shows a file icon and its name (EC-036-1)', async () => {
    fetchItems.mockResolvedValue(page([item('p', { name: 'plan.pdf', contentType: 'application/pdf', thumbUrl: null })]))
    const { container } = render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    expect(await screen.findByText('plan.pdf')).toBeTruthy()
    expect(container.querySelector('.al-tile-file svg')).not.toBeNull()
    expect(container.querySelector('img')).toBeNull()
  })

  it('a thumbnail that fails to load falls back to the icon and the name (EC-037-1)', async () => {
    fetchItems.mockResolvedValue(page([item('a')]))
    const { container } = render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    fireEvent.error(await screen.findByRole('img'))
    expect(await screen.findByText('a.png')).toBeTruthy()
    expect(container.querySelector('.al-tile-file svg')).not.toBeNull()
  })

  it('Show more appends the next page by cursor, and goes away on the last page', async () => {
    fetchItems.mockResolvedValueOnce(page([item('a')], 'c2')).mockResolvedValueOnce(page([item('b')]))
    const { container } = render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Show more' }))
    await waitFor(() => expect(container.querySelectorAll('li')).toHaveLength(2))
    expect(fetchItems).toHaveBeenLastCalledWith('abcd2345', 'c2')
    expect(screen.queryByRole('button', { name: 'Show more' })).toBeNull()
  })

  it('a failed next page keeps the grid and offers to try again', async () => {
    fetchItems.mockResolvedValueOnce(page([item('a')], 'c2')).mockResolvedValueOnce({ kind: 'error' }).mockResolvedValueOnce(page([item('b')]))
    const { container } = render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Show more' }))
    expect(await screen.findByText('Could not load more photos.')).toBeTruthy()
    expect(container.querySelectorAll('li')).toHaveLength(1)
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
    await waitFor(() => expect(container.querySelectorAll('li')).toHaveLength(2))
  })

  it('an expired token asks the page to gate again', async () => {
    fetchItems.mockResolvedValue({ kind: 'gated' })
    const onGated = vi.fn()
    render(<AlbumGrid linkId="abcd2345" onGated={onGated} />)
    await waitFor(() => expect(onGated).toHaveBeenCalledTimes(1))
  })

  it('right arrow on the last item wraps to the first (AC-036-3 AC1)', async () => {
    fetchItems.mockResolvedValue(page([item('a'), item('b'), item('c')]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    fireEvent.click((await screen.findAllByRole('button', { name: 'c.png' }))[0])
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(within(dialog).getByRole('img').getAttribute('src')).toBe('https://blob.example/full/c'))
    fireEvent.keyDown(window, { key: 'ArrowRight' })
    await waitFor(() => expect(within(screen.getByRole('dialog')).getByRole('img').getAttribute('src')).toBe('https://blob.example/full/a'))
    fireEvent.keyDown(window, { key: 'ArrowLeft' })
    await waitFor(() => expect(within(screen.getByRole('dialog')).getByRole('img').getAttribute('src')).toBe('https://blob.example/full/c'))
  })

  it('Escape closes and focus returns to the opened tile (AC2)', async () => {
    fetchItems.mockResolvedValue(page([item('a'), item('b')]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    const tile = (await screen.findAllByRole('button', { name: 'b.png' }))[0]
    fireEvent.click(tile)
    await screen.findByRole('dialog')
    fireEvent.keyDown(window, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(document.activeElement).toBe(tile)
  })

  it('a tile without a thumbnail still opens the full image (EC-037-1)', async () => {
    fetchItems.mockResolvedValue(page([item('a', { thumbUrl: null })]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'a.png' }))
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(within(dialog).getByRole('img').getAttribute('src')).toBe('https://blob.example/full/a'))
  })

  function swipe(btn: HTMLElement, from: [number, number], to: [number, number]): void {
    const touch = (xy: [number, number]) => [{ clientX: xy[0], clientY: xy[1] }]
    const startEv = createEvent.touchStart(btn)
    Object.defineProperty(startEv, 'touches', { value: touch(from) })
    fireEvent(btn, startEv)
    const endEv = createEvent.touchEnd(btn)
    Object.defineProperty(endEv, 'changedTouches', { value: touch(to) })
    fireEvent(btn, endEv)
  }

  it('a sideways swipe on a tile opens the lightbox at that tile (FR-037-1)', async () => {
    fetchItems.mockResolvedValue(page([item('a'), item('b')]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    swipe((await screen.findAllByRole('button', { name: 'b.png' }))[0], [200, 100], [100, 110])
    const dialog = await screen.findByRole('dialog')
    expect(dialog.getAttribute('aria-label')).toBe('b.png')
  })

  it('a swipe up in the lightbox closes it and the grid is where I left it (US-037-02)', async () => {
    fetchItems.mockResolvedValue(page([item('a'), item('b'), item('c')]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    const tile = (await screen.findAllByRole('button', { name: 'b.png' }))[0]
    const focusSpy = vi.spyOn(tile, 'focus')
    fireEvent.click(tile)
    const dialog = await screen.findByRole('dialog')
    swipe(dialog, [100, 400], [105, 200])
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(document.activeElement).toBe(tile)
    expect(focusSpy).toHaveBeenCalledWith({ preventScroll: true })
    expect(screen.getAllByRole('listitem')).toHaveLength(3)
    expect(fetchItems).toHaveBeenCalledTimes(1)
  })

  it('a vertical swipe on a tile does not open the lightbox (scroll)', async () => {
    fetchItems.mockResolvedValue(page([item('a')]))
    render(<AlbumGrid linkId="abcd2345" onGated={() => undefined} />)
    swipe(await screen.findByRole('button', { name: 'a.png' }), [100, 300], [105, 100])
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})
