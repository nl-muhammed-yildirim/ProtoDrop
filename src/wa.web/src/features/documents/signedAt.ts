/**
 * US-031-02 (FR-031-3): the signer's AgreedOn moment, localized for display only. The input is always the server's UTC
 * instant from the API; no client clock is read. Lazy-only (SignerPage, DocumentTrackingPage) to keep it out of the
 * landing bundle (TA-8.4).
 */
import { formatDate } from '../../core/i18n/format'

export const SIGNED_AT_TIME: Intl.DateTimeFormatOptions = { hour: '2-digit', minute: '2-digit' }

/** Date and time of a signature in the current i18n locale; '' for an unparsable value. */
export function formatSignedAt(iso: string): string {
  return formatDate(iso, SIGNED_AT_TIME)
}
