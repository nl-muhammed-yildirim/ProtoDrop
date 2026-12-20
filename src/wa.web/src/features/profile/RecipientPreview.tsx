import i18n from '../../core/i18n/init'
import { senderHeadline } from '../recipient/senderLine'

/** Sample file count in the preview headline (mockup "sent you 3 files"); not a limit. */
export const PREVIEW_FILE_COUNT = 3

interface RecipientPreviewProps {
  name: string               // live display-name input
  fallbackName: string       // what the server saves for a blank name (email local part)
  orgName: string | null     // live org-name input
  logoUrl: string | null     // stored logo URL
  branded: boolean           // server brandingEnabled === true
}

/** US-067-02 (AC-067-2.2): the sender block of the download page, same rules as RecipientPage (org and logo only with Branding). */
export function RecipientPreview({ name, fallbackName, orgName, logoUrl, branded }: RecipientPreviewProps) {
  const person = name.trim() === '' ? fallbackName : name
  const sender = senderHeadline(person, branded ? orgName : null)
  const logo = branded ? logoUrl : null
  return (
    <div className="pf-preview" role="group" aria-label={i18n.t('profile.recipients.previewLabel')}>
      {logo !== null && <img className="pf-preview-logo" src={logo} alt="" />}
      <div className="pf-preview-text">
        {sender.orgLine !== null && <span className="pf-preview-org">{sender.orgLine}</span>}
        <strong className="pf-preview-headline">
          {sender.name !== null
            ? i18n.t('recipient.active.headline', { name: sender.name, count: PREVIEW_FILE_COUNT })
            : i18n.t('recipient.active.receivedHeadline', { count: PREVIEW_FILE_COUNT })}
        </strong>
      </div>
    </div>
  )
}

export default RecipientPreview
