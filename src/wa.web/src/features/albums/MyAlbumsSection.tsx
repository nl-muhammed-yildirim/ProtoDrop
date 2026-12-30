import { useCallback, useEffect, useState } from 'react'
import type { MouseEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { albumDetailPath, NEW_ALBUM_PATH } from './albumsRoute'
import { listMyAlbums } from './albums'
import type { AlbumRow } from './albums'

type State = { kind: 'loading' } | { kind: 'ok'; items: AlbumRow[] } | { kind: 'error' }

function newAlbum(): void {
  window.history.pushState('', '', NEW_ALBUM_PATH)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

function openAlbum(e: MouseEvent<HTMLAnchorElement>, path: string): void {
  if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return // new tab / window: the browser's job
  e.preventDefault()
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/** T-034-01-02: the 64×64 cover; the placeholder box for an empty album, an item without a thumbnail, or a picture that fails to load. */
function RowThumb({ url }: { url: string | null }): ReactElement {
  const [broken, setBroken] = useState(false)
  if (url === null || url === '' || broken) return <span className="ma-thumb" aria-hidden="true" />
  return <img className="ma-thumb" src={url} alt="" loading="lazy" decoding="async" onError={() => setBroken(true)} />
}

/**
 * US-034-01 (F-ALB-001): the "My albums" section of My Files, rendered only while feature.albums is on.
 * Header row = h2 + New album; an empty list shows the tagline only; a load failure shows an inline retry;
 * each row shows the album cover (T-034-01-02).
 */
export default function MyAlbumsSection(): ReactElement {
  const [state, setState] = useState<State>({ kind: 'loading' })

  const load = useCallback(async (): Promise<void> => {
    setState({ kind: 'loading' })
    const out = await listMyAlbums()
    setState(out.kind === 'ok' ? { kind: 'ok', items: out.items } : { kind: 'error' })
  }, [])

  useEffect(() => { void load() }, [load])

  return (
    <section className="mf-collections ma-section" aria-labelledby="ma-heading">
      <div className="mf-collections-head">
        <h2 id="ma-heading" className="mf-collections-heading">{i18n.t('files.albums.heading')}</h2>
        <button type="button" className="btn-secondary mf-collections-new" onClick={newAlbum}>{i18n.t('files.albums.newAlbum')}</button>
      </div>
      {state.kind === 'ok' && state.items.length === 0 && <p className="mf-collections-tagline">{i18n.t('files.albums.tagline')}</p>}
      {state.kind === 'error' && (
        <div className="ma-error" role="alert">
          <p className="mf-collections-tagline">{i18n.t('files.albums.loadFailed')}</p>
          <button type="button" className="btn-secondary" onClick={() => { void load() }}>{i18n.t('files.albums.retry')}</button>
        </div>
      )}
      {state.kind === 'ok' && state.items.length > 0 && (
        <ul className="ma-list">
          {state.items.map((a) => (
            <li key={a.id} className="ma-row">
              <RowThumb url={a.coverThumbUrl ?? null} />
              <div className="ma-body">
                <span className="ma-title"><a className="al-link" href={albumDetailPath(a.id)} onClick={(e) => openAlbum(e, albumDetailPath(a.id))}>{a.title}</a></span>
                <span className="ma-meta">
                  {i18n.t('files.albums.itemCount', { count: a.itemCount })} · {a.maxSizeBytes == null ? formatBytes(a.sizeBytes) : i18n.t('files.albums.sizeOfCap', { used: formatBytes(a.sizeBytes), cap: formatBytes(a.maxSizeBytes) })}
                </span>
              </div>
              <span className={`mf-chip ${a.status === 'active' ? 'mf-chip-green' : 'mf-chip-gray'}`}>
                {i18n.t(a.status === 'active' ? 'files.albums.statusActive' : 'files.albums.statusClosed')}
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
