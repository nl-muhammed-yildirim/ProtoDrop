import { useEffect, useRef, useState } from 'react'
import type { MouseEvent as ReactMouseEvent, ReactElement, TouchEvent as ReactTouchEvent } from 'react'

import { formatBytes } from '../../core/upload/formatBytes'
import i18n from '../../core/i18n/init'
import { useFocusTrap } from '../../core/ui/useFocusTrap'
import { downloadPlatform } from './albumDownload'
import { fetchAlbumItemUrl } from './albumItemUrl'
import { fetchOwnerAlbumItemUrl } from './ownerAlbum'
import { swipeAction } from './albumSwipe'
import type { AlbumGridItem } from './publicAlbum'

/** Index in 0..n-1 that wraps around at both ends (last + 1 = first, first - 1 = last). */
export function wrapIndex(i: number, n: number): number {
  return ((i % n) + n) % n
}

interface CachedUrl { url: string; expiresAt: number }
type View = { id: string; status: 'loading' | 'failed' } | { id: string; status: 'ready'; url: string }

const REFRESH_MARGIN_MS = 60_000
const DOWNLOADED_MS = 2_000 // US-037-03: how long the button reads "Downloaded"

/**
 * US-036-03 (F-ALB-003, FR-036-4): full-bleed view of one album item over the grid. An image shows as `img`, a video inline with controls,
 * anything else as a file card. The original comes from a short-lived read URL minted on demand (cached until a minute before it ends); Download
 * mints a fresh attachment SAS and lets the browser save the file (US-037-03: Files on iOS, Downloads on Android). Prev/next wrap around the loaded items; Escape closes (focus trap).
 * On a phone a swipe left/right shows the next/previous item and a swipe up closes; pinch-zoom stays native on the media (US-037-02).
 * T-036-02-02: with `owner` the URLs come from the owner routes (no password) and an item that is not the cover offers Set as cover.
 */
export default function AlbumLightbox({ linkId, items, index, onIndexChange, onClose, onGated, owner }: {
  linkId: string
  items: AlbumGridItem[]
  index: number
  onIndexChange: (index: number) => void
  onClose: () => void
  onGated: () => void
  owner?: { albumId: string; onSetCover: (itemId: string) => Promise<boolean> }
}): ReactElement {
  const dialogRef = useRef<HTMLDivElement>(null)
  const touchStart = useRef<{ x: number; y: number } | null>(null)
  const cache = useRef(new Map<string, CachedUrl>())
  const onGatedRef = useRef(onGated)
  onGatedRef.current = onGated
  const [view, setView] = useState<View>({ id: '', status: 'loading' })
  const [brokenId, setBrokenId] = useState<string | null>(null)
  const [download, setDownload] = useState<{ id: string; state: 'busy' | 'done' | 'failed' } | null>(null)
  const [cover, setCover] = useState<{ id: string; state: 'busy' | 'failed' } | null>(null)

  const item = items[index]
  const count = items.length
  useFocusTrap(dialogRef, { onEscape: onClose })

  useEffect(() => {
    const cached = cache.current.get(item.id)
    if (cached && Date.now() < cached.expiresAt - REFRESH_MARGIN_MS) {
      setView({ id: item.id, status: 'ready', url: cached.url })
      return undefined
    }
    setView({ id: item.id, status: 'loading' })
    let current = true
    void (owner ? fetchOwnerAlbumItemUrl(owner.albumId, item.id) : fetchAlbumItemUrl(linkId, item.id)).then((outcome) => {
      if (!current) return // a late reply for an item the guest already left
      if (outcome.kind === 'url') {
        cache.current.set(item.id, { url: outcome.url, expiresAt: outcome.expiresAt })
        setView({ id: item.id, status: 'ready', url: outcome.url })
      } else if (outcome.kind === 'gated') {
        onGatedRef.current() // the unlock token expired: the page asks for the password again
      } else {
        setView({ id: item.id, status: 'failed' })
      }
    })
    return () => { current = false }
  }, [linkId, item.id, owner?.albumId])

  useEffect(() => {
    if (count < 2) return undefined
    const onKeyDown = (event: KeyboardEvent): void => {
      if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return
      if (event.target instanceof HTMLVideoElement) return // the video uses the arrows to seek
      event.preventDefault()
      onIndexChange(wrapIndex(index + (event.key === 'ArrowRight' ? 1 : -1), count))
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [index, count, onIndexChange])

  useEffect(() => {
    if (download?.state !== 'done') return undefined
    const timer = setTimeout(() => setDownload(null), DOWNLOADED_MS)
    return () => clearTimeout(timer)
  }, [download])

  const current = view.id === item.id ? view : { id: item.id, status: 'loading' as const }
  const url = current.status === 'ready' ? current.url : null
  const isImage = item.contentType.toLowerCase().startsWith('image/') && brokenId !== item.id
  const isVideo = item.contentType.toLowerCase().startsWith('video/')

  const onTouchStart = (e: ReactTouchEvent<HTMLDivElement>): void => {
    const t = e.touches[0] as Touch | undefined
    const zoomed = (window.visualViewport?.scale ?? 1) > 1 // pinch-zoomed: a one-finger move pans the photo (EC-037-3)
    const onVideo = e.target instanceof Element && e.target.closest('video') !== null // the controls scrub sideways
    touchStart.current = e.touches.length !== 1 || t === undefined || zoomed || onVideo ? null : { x: t.clientX, y: t.clientY }
  }
  const onTouchEnd = (e: ReactTouchEvent<HTMLDivElement>): void => {
    const s = touchStart.current
    const end = e.changedTouches[0] as Touch | undefined
    touchStart.current = null
    if (s === null || end === undefined) return
    const action = swipeAction(end.clientX - s.x, end.clientY - s.y)
    if (action === 'dismiss') onClose()
    else if (action !== null && count > 1) onIndexChange(wrapIndex(index + (action === 'next' ? 1 : -1), count))
  }

  const onDownload = (e: ReactMouseEvent<HTMLAnchorElement>): void => {
    e.preventDefault() // a fresh 30-minute SAS per tap: a lightbox left open past the view URL's expiry still downloads (US-037-03)
    if (download?.state === 'busy') return
    const id = item.id
    setDownload({ id, state: 'busy' })
    void (owner ? fetchOwnerAlbumItemUrl(owner.albumId, id, downloadPlatform()) : fetchAlbumItemUrl(linkId, id, undefined, downloadPlatform())).then((outcome) => {
      if (outcome.kind === 'url') {
        window.location.href = outcome.url // attachment SAS: iOS Safari saves to Files, Android to Downloads; the page stays (FR-037-3)
        setDownload({ id, state: 'done' })
      } else if (outcome.kind === 'gated') {
        setDownload(null)
        onGatedRef.current()
      } else {
        setDownload({ id, state: 'failed' }) // the button stays Download: the next tap is the retry
      }
    })
  }
  const onSetCover = (): void => {
    if (owner === undefined || cover?.state === 'busy') return
    const id = item.id
    setCover({ id, state: 'busy' })
    void owner.onSetCover(id).then((ok) => { if (!ok) setCover({ id, state: 'failed' }) }) // on success the grid closes this view
  }
  const coverBusy = cover?.id === item.id && cover.state === 'busy'
  const coverFailed = cover?.id === item.id && cover.state === 'failed'
  const done = download?.id === item.id && download.state === 'done'
  const failed = download?.id === item.id && download.state === 'failed'

  return (
    <div ref={dialogRef} className="al-lb" role="dialog" aria-modal="true" aria-label={item.name} onTouchStart={onTouchStart} onTouchEnd={onTouchEnd}>
      <div className="al-lb-top">
        <button type="button" className="al-lb-btn" aria-label={i18n.t('albums.lightbox.close')} onClick={onClose}>×</button>
      </div>
      <div className="al-lb-stage">
        {count > 1 && (
          <button type="button" className="al-lb-btn al-lb-prev" aria-label={i18n.t('albums.lightbox.prev')} onClick={() => onIndexChange(wrapIndex(index - 1, count))}>‹</button>
        )}
        <div className="al-lb-media">
          {current.status === 'loading' && <p role="status">{i18n.t('collect.guest.loading')}</p>}
          {current.status === 'failed' && <p role="alert">{i18n.t('albums.lightbox.loadFailed')}</p>}
          {url !== null && isImage && <img className="al-lb-img" src={url} alt={item.name} onError={() => setBrokenId(item.id)} />}
          {url !== null && !isImage && isVideo && <video className="al-lb-img" src={url} controls playsInline preload="metadata" />}
          {url !== null && !isImage && !isVideo && <FileCard item={item} />}
        </div>
        {count > 1 && (
          <button type="button" className="al-lb-btn al-lb-next" aria-label={i18n.t('albums.lightbox.next')} onClick={() => onIndexChange(wrapIndex(index + 1, count))}>›</button>
        )}
      </div>
      <div className="al-lb-caption">
        <span className="al-lb-name">{item.name}</span>
        <span className="al-lb-size">{formatBytes(item.sizeBytes)}</span>
        {url !== null && (
          <a className={done ? 'btn-secondary al-lb-download al-lb-download-done' : 'btn-secondary al-lb-download'} href={url} onClick={onDownload}>
            {done ? i18n.t('albums.lightbox.downloaded') : i18n.t('recipient.active.downloadButton')}
          </a>
        )}
        {failed && <p role="alert" className="al-lb-download-error">{i18n.t('albums.lightbox.loadFailed')}</p>}
        {owner !== undefined && !item.isCover && (
          <button type="button" className="btn-secondary al-lb-cover" aria-disabled={coverBusy || undefined} onClick={onSetCover}>
            {i18n.t('albums.grid.setCover')}
          </button>
        )}
        {coverFailed && <p role="alert" className="al-lb-download-error">{i18n.t('albums.grid.coverFailed')}</p>}
      </div>
    </div>
  )
}

function FileCard({ item }: { item: AlbumGridItem }): ReactElement {
  return (
    <div className="al-lb-file">
      <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
        <path d="M14 2v6h6" />
      </svg>
      <span>{item.name}</span>
      <span>{formatBytes(item.sizeBytes)}</span>
    </div>
  )
}
