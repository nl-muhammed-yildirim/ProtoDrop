import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { fetchAlbumItems } from './publicAlbum'
import type { AlbumGridItem } from './publicAlbum'

/**
 * US-036-02 (F-ALB-003): the guest grid of an album: the cover first with a "Cover" chip, then upload order, 3/2/1 columns.
 * An image or video shows the thumbnail the uploader's browser made; any other type, and a thumbnail that fails to load, shows a file
 * icon and the name. Pages come from the cursor; "Show more" appends the next one.
 */
export default function AlbumGrid({ linkId, onGated }: { linkId: string; onGated: () => void }): ReactElement | null {
  const [items, setItems] = useState<AlbumGridItem[] | null>(null)
  const [cursor, setCursor] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)
  const [loading, setLoading] = useState(false)
  const generation = useRef(0)
  const loadingRef = useRef(false)

  const load = useCallback((after: string | null) => {
    if (loadingRef.current) return
    loadingRef.current = true
    setLoading(true)
    setFailed(false)
    const mine = generation.current
    void fetchAlbumItems(linkId, after).then((outcome) => {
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
  }, [linkId, onGated])

  useEffect(() => {
    generation.current += 1
    loadingRef.current = false
    setItems(null)
    setCursor(null)
    load(null)
    return () => { generation.current += 1 }
  }, [linkId])

  if (items === null) {
    return failed ? <Retry onRetry={() => load(null)} /> : <p role="status">{i18n.t('albums.page.loading')}</p>
  }
  if (items.length === 0) return <p className="al-empty">{i18n.t('albums.grid.empty')}</p>

  return (
    <>
      <ul className="al-grid">
        {items.map((item) => <Tile key={item.id} item={item} />)}
      </ul>
      {(cursor !== null || failed) && (
        <div className="al-grid-more">
          {failed && <p role="alert" className="al-empty">{i18n.t('albums.grid.loadFailed')}</p>}
          <button type="button" className="btn-secondary" disabled={loading} onClick={() => load(cursor)}>
            {i18n.t(failed ? 'albums.grid.retry' : 'albums.grid.more')}
          </button>
        </div>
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

function Tile({ item }: { item: AlbumGridItem }): ReactElement {
  const [broken, setBroken] = useState(false)
  const showImage = item.thumbUrl !== null && !broken
  return (
    <li className="al-tile">
      {showImage ? (
        <img className="al-tile-img" src={item.thumbUrl ?? undefined} alt={item.name} loading="lazy" onError={() => setBroken(true)} />
      ) : (
        <div className="al-tile-file">
          <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
            <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
            <path d="M14 2v6h6" />
          </svg>
          <span className="al-tile-name">{item.name}</span>
        </div>
      )}
      {item.isCover && <span className="mf-chip mf-chip-gray al-cover-chip">{i18n.t('albums.grid.cover')}</span>}
    </li>
  )
}
