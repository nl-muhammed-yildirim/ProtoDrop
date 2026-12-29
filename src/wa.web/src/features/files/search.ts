// US-045-01 (FR-045-1, EC-045-3, UI notes): My Files search helpers — pure, unit-tested.
export const SEARCH_DEBOUNCE_MS = 300
/** Mirrors the server's SearchTerm.MaxLength — the UI trims before submit so Q_TOO_LONG is a server-side backstop only. */
export const SEARCH_MAX_LENGTH = 100

export function normalizeQuery(raw: string): string {
  return raw.trim().slice(0, SEARCH_MAX_LENGTH)
}

/** US-043-04: the optional workspaceId (an id or "all") narrows the list to one workspace; absent = server default. */
export function buildListUrl(base: string, status: string, q: string, cursor: string | null, workspaceId: string | null = null): string {
  let url = `${base}/transfers?status=${status}`
  if (q !== '') url += `&q=${encodeURIComponent(q)}`
  if (workspaceId !== null) url += `&workspaceId=${encodeURIComponent(workspaceId)}`
  if (cursor !== null) url += `&cursor=${encodeURIComponent(cursor)}`
  return url
}
