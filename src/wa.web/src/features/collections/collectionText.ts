/**
 * US-025-01 (FR-025-1, EC-025-3): collection text caps and normalizers.
 * The caps mirror Collection.TitleMaxLength / DescriptionMaxLength in wa.domain/Collection.cs (D-23); the server is the
 * authority and collectionText.test.ts reads that file so the two cannot drift. Lengths count UTF-16 code units
 * (String.length), which matches both the NVARCHAR width and the input's maxlength.
 */

export const COLLECTION_TITLE_MAX = 80
export const COLLECTION_DESCRIPTION_MAX = 500

/** Same rule as CollectionText.NormalizeTitle: each run of CR/LF becomes one space, then trim. */
export function normalizeTitle(title: string): string {
  return title.replace(/[\r\n]+/g, ' ').trim()
}

/** Same rule as CollectionText.NormalizeDescription: CRLF/CR become LF, then trim; empty becomes null. */
export function normalizeDescription(description: string): string | null {
  const text = description.replace(/\r\n/g, '\n').replace(/\r/g, '\n').trim()
  return text.length === 0 ? null : text
}
