/** Server default for an unnamed sender (F-TRF-002, SendTransfer.cs ResolveSenderName) — mirrored for blank wire values. */
export const ANONYMOUS_SENDER = 'Anonymous'

/** F-PRF-001 FR-021-2 / US-021-03: person first, org second; blank parts dropped, never a dangling separator. */
export function formatSenderLine(personName: string, orgName: string | null): string {
  const person = personName.trim()
  const org = orgName?.trim() ?? ''
  if (person !== '' && org !== '') return `${person} · ${org}`
  return person || org || ANONYMOUS_SENDER
}

/**
 * US-063-02 / EC-063-2.1: splits the sender into the headline name and the optional org line. The person is the trimmed
 * name unless blank or the server's Anonymous default; without a person the org moves into the headline (never repeated).
 */
export function senderHeadline(personName: string, orgName: string | null): { name: string | null; orgLine: string | null } {
  const trimmed = personName.trim()
  const person = trimmed === '' || trimmed === ANONYMOUS_SENDER ? null : trimmed
  const org = orgName?.trim() || null
  if (person !== null) return { name: person, orgLine: org }
  return { name: org, orgLine: null }
}
