import { useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import CollectLinkField from '../collections/CollectLinkField'
import { parseRecipients, validateAddress } from '../sender/recipients'
import { albumUrl } from './albums'
import { inviteToAlbum } from './contribution'

/**
 * US-035-01 (F-ALB-002): the owner's Share section — the public link with a Copy button, and a comma-separated email field.
 * The owner's own address is allowed (EC-035-1). More addresses than MAX_EMAILS is refused here before any request (EC-035-4).
 * US-035-02 (FR-035-2): the sentence under the link states that it doesn't expire.
 */
export default function AlbumShareSection({ albumId, linkId, maxEmails, onNotFound }: {
  albumId: string
  linkId: string
  maxEmails: number | null
  onNotFound: () => void
}): ReactElement {
  const [value, setValue] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const [sent, setSent] = useState<number | null>(null)

  const submit = async (e: FormEvent): Promise<void> => {
    e.preventDefault()
    if (sending) return
    setProblem(null)
    setSent(null)
    const list = parseRecipients(value)
    if (list.length === 0 || !list.every(validateAddress)) {
      setError(i18n.t('albums.share.emailInvalid'))
      return
    }
    if (maxEmails !== null && list.length > maxEmails) {
      setError(i18n.t('albums.share.tooMany', { max: maxEmails }))
      return
    }
    setError(null)
    setSending(true)
    const outcome = await inviteToAlbum(albumId, list)
    setSending(false)
    if (outcome.kind === 'invited') {
      setValue('')
      setSent(outcome.count)
    }
    else if (outcome.kind === 'tooMany') {
      const max = outcome.max ?? maxEmails
      setError(max === null ? i18n.t('albums.share.emailInvalid') : i18n.t('albums.share.tooMany', { max }))
    }
    else if (outcome.kind === 'invalid') setError(i18n.t('albums.share.emailInvalid'))
    else if (outcome.kind === 'notFound') onNotFound()
    else setProblem(i18n.t('albums.share.inviteFailed'))
  }

  return (
    <section className="cp-form al-share" aria-labelledby="al-share-title">
      <h2 id="al-share-title" className="mf-collections-heading">{i18n.t('albums.share.heading')}</h2>
      <CollectLinkField url={albumUrl(linkId)} />
      <p className="al-persistent" id="al-share-persistent">{i18n.t('albums.share.persistent')}</p>
      <form noValidate onSubmit={(e) => void submit(e)}>
        <div className="cp-field">
          <label className="pf-label" htmlFor="al-share-emails">{i18n.t('albums.share.emailLabel')}</label>
          <input id="al-share-emails" className="cc-input" type="text" inputMode="email" autoComplete="off" value={value}
            aria-invalid={error ? true : undefined} aria-describedby={error ? 'al-share-error al-share-help' : 'al-share-help'}
            onChange={(e) => { setValue(e.target.value); setError(null) }} />
          {error && <p className="cp-field-error" id="al-share-error" role="alert">{error}</p>}
          <p className="cp-note" id="al-share-help">{i18n.t('albums.share.emailHelp')}</p>
        </div>
        {problem && <p className="cp-problem" role="alert">{problem}</p>}
        <p className="al-added" role="status">{sent === null ? '' : i18n.t('albums.share.invited', { count: sent })}</p>
        <div className="cp-actions">
          <button type="submit" className="btn-secondary" disabled={sending}>{i18n.t('albums.share.inviteButton')}</button>
        </div>
      </form>
    </section>
  )
}
