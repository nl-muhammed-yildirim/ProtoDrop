import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import AlbumLightbox from './AlbumLightbox'
import { isHorizontalSwipe } from './albumSwipe'
import { fetchOwnerAlbumItems, setAlbumCover } from './ownerAlbum'
import { fetchAlbumItems } from './publicAlbum'
import type { AlbumGridItem } from './publicAlbum'

/**
 * US-036-02 (F-ALB-003): the guest grid of an album: the cover first with a "Cover" chip, then upload order, 3/2/1 columns.
 * An image or video shows the thumbnail the uploader's browser made; any other type, and a thumbnail that fails to load, shows a file
 * icon and the name. Pages come from the cursor; "Show more" appends the next one. A tap or a sideways swipe on a tile opens the lightbox (US-036-03, US-037-01); closing it puts
 * focus back on that tile.
 * T-036-02-02: with `owner` the pages come from the owner route (no password), and the lightbox offers Set as cover: the grid then reloads its first page, so the new cover is first with the chip, and focus moves to the first tile.
 */
export default function AlbumGrid({ linkId, onGated, owner }: { linkId: string; onGated: () => void; owner?: { albumId: string } }): ReactElement | null {
  const [items, setItems] = useState<AlbumGridItem[] | null>(null)
  const [cursor, setCursor] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)
  const [loading, setLoading] = useState(false)
  const generation = useRef(0)
  const loadingRef = useRef(false)
  const [openIndex, setOpenIndex] = useState<number | null>(null)
  const openerRef = useRef<HTMLButtonElement | null>(null)
  const [coverNote, setCoverNote] = useState('')
  const focusFirst = useRef(false)
  const listRef = useRef<HTMLUListElement>(null)
  const ownerAlbumId = owner?.albumId

  const load = useCallback((after: string | null) => {
    if (loadingRef.current) return
    loadingRef.current = true
    setLoading(true)
    setFailed(false)
    const mine = generation.current
    void (ownerAlbumId === undefined ? fetchAlbumItems(linkId, after) : fetchOwnerAlbumItems(ownerAlbumId, after)).then((outcome) => {
      if (mine !== generation.current) return
      loadingRef.current = false
      setLoading(false)
      if (outcome.kind === 'page') {
        setItems((prev) => (after === null ? outcome.items : [...(prev ?? []), ...outcome.items]))
        setCursor(outcome.nextCursor)
      } else if (outcome.kind === 'gated') {
        onGated() // the unlock token expired: the page asks for the password again
      } else {
        setFailed(true)
      }
    })
  }, [linkId, onGated, ownerAlbumId])

  useEffect(() => {
    generation.current += 1
    loadingRef.current = false
    setItems(null)
    setCursor(null)
    load(null)
    return () => { generation.current += 1 }
  }, [linkId, ownerAlbumId])

  // Focus goes back to the opened tile after the lightbox unmounts (Safari does not focus a clicked button, so the trap's own restore is not enough); preventScroll keeps the grid where the guest left it (US-037-02).
  useEffect(() => {
    if (openIndex === null && openerRef.current?.isConnected) {
      openerRef.current.focus({ preventScroll: true })
      openerRef.current = null
    }
  }, [openIndex])

  // After Set as cover the reloaded grid puts the new cover first; focus follows it (the opened tile is gone).
  useEffect(() => {
    if (focusFirst.current && items !== null && items.length > 0) {
      focusFirst.current = false
      listRef.current?.querySelector('button')?.focus({ preventScroll: true })
    }
  }, [items])

  const setCover = useCallback(async (itemId: string): Promise<boolean> => {
    if (ownerAlbumId === undefined) return false
    const outcome = await setAlbumCover(ownerAlbumId, itemId)
    if (outcome.kind !== 'ok') return false
    openerRef.current = null
    focusFirst.current = true
    setOpenIndex(null)
    generation.current += 1
    loadingRef.current = false
    load(null)
    setCoverNote(i18n.t('albums.grid.coverSet'))
    return true
  }, [ownerAlbumId, load])

  const open = useCallback((el: HTMLButtonElement, index: number) => {
    openerRef.current = el
    setOpenIndex(index)
  }, [])

  if (items === null) {
    return failed ? <Retry onRetry={() => load(null)} /> : <p role="status">{i18n.t('albums.page.loading')}</p>
  }
  if (items.length === 0) return <p className="al-empty">{i18n.t('albums.grid.empty')}</p>

  return (
    <>
      {ownerAlbumId !== undefined && <p className="al-added" role="status">{coverNote}</p>}
      <ul className="al-grid" ref={listRef}>
        {items.map((item, index) => <Tile key={item.id} item={item} index={index} onOpen={open} />)}
      </ul>
      {(cursor !== null || failed) && (
        <div className="al-grid-more">
          {failed && <p role="alert" className="al-empty">{i18n.t('albums.grid.loadFailed')}</p>}
          <button type="button" className="btn-secondary" disabled={loading} onClick={() => load(cursor)}>
            {i18n.t(failed ? 'albums.grid.retry' : 'albums.grid.more')}
          </button>
        </div>
      )}
      {openIndex !== null && items[openIndex] && (
        <AlbumLightbox linkId={linkId} items={items} index={openIndex} onIndexChange={setOpenIndex} onClose={() => setOpenIndex(null)} onGated={onGated}
          owner={ownerAlbumId === undefined ? undefined : { albumId: ownerAlbumId, onSetCover: setCover }} />
      )}
    </>
  )
}

function Retry({ onRetry }: { onRetry: () => void }): ReactElement {
  return (
    <div className="al-grid-more">
      <p role="alert" className="al-empty">{i18n.t('albums.grid.loadFailed')}</p>
      <button type="button" className="btn-secondary" onClick={onRetry}>{i18n.t('albums.grid.retry')}</button>
    </div>
  )
}

function Tile({ item, index, onOpen }: { item: AlbumGridItem; index: number; onOpen: (el: HTMLButtonElement, index: number) => void }): ReactElement {
  const [broken, setBroken] = useState(false)
  const showImage = item.thumbUrl !== null && !broken
  const start = useRef<{ x: number; y: number } | null>(null)
  return (
    <li className="al-tile">
      <button
        type="button"
        className="al-tile-btn"
        onClick={(e) => onOpen(e.currentTarget, index)}
        onTouchStart={(e) => {
          const t = e.touches[0] as Touch | undefined
          start.current = t === undefined ? null : { x: t.clientX, y: t.clientY }
        }}
        onTouchEnd={(e) => {
          const s = start.current
          const end = e.changedTouches[0] as Touch | undefined
          start.current = null
          if (s !== null && end !== undefined && isHorizontalSwipe(end.clientX - s.x, end.clientY - s.y)) onOpen(e.currentTarget, index)
        }}
      >
        {showImage ? (
          <img className="al-tile-img" src={item.thumbUrl ?? undefined} alt={item.name} loading="lazy" decoding="async" onError={() => setBroken(true)} />
        ) : (
          <div className="al-tile-file">
            <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
              <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
              <path d="M14 2v6h6" />
            </svg>
            <span className="al-tile-name">{item.name}</span>
          </div>
        )}
      </button>
      {item.isCover && <span className="mf-chip mf-chip-gray al-cover-chip">{i18n.t('albums.grid.cover')}</span>}
    </li>
  )
}
