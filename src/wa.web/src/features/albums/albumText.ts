import { normalizeTitle } from '../collections/collectionText'

/**
 * US-034-01 (F-ALB-001): album title cap. Mirrors Album.TitleMaxLength in wa.domain/Album.cs; the server is the
 * authority and albumText.test.ts reads that file so the two cannot drift. The title rule (CR/LF runs become one
 * space, then trim) is the Collection rule, reused.
 */

export const ALBUM_TITLE_MAX = 80

export { normalizeTitle }
