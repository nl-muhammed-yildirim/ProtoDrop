import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/** T-030-01-02: client for GET /api/v1/documents, the sender's own documents, newest first, one cursor page at a time. */

export interface MyDocumentRow {
  id: string
  linkId: string
  title: string
  status: string
  signedCount: number
  signerCount: number
  createdAt: string
}

export type MyDocumentsPage = { kind: 'ok'; items: MyDocumentRow[]; nextCursor: string | null } | { kind: 'error' }

/** One page of the list; pass the previous page's nextCursor to load the next one. Any failure is `{ kind: 'error' }`. */
export async function listMyDocuments(cursor: string | null): Promise<MyDocumentsPage> {
  try {
    const url = cursor === null ? `${API_BASE}/documents` : `${API_BASE}/documents?cursor=${encodeURIComponent(cursor)}`
    const res = await fetch(url, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return { kind: 'error' }
    const dto = (await res.json()) as { items?: MyDocumentRow[]; nextCursor?: string | null }
    return {
      kind: 'ok',
      items: Array.isArray(dto.items) ? dto.items : [],
      nextCursor: typeof dto.nextCursor === 'string' && dto.nextCursor !== '' ? dto.nextCursor : null,
    }
  } catch {
    return { kind: 'error' }
  }
}

/** The sender's tracking page for a document. */
export function documentTrackingPath(linkId: string): string {
  return `/sign/${linkId}`
}
