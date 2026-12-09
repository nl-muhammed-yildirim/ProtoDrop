import type { ReactNode } from 'react'

/**
 * Type badge (T-064-01-01, shared by T-064-04-01): the 1-4 char extension uppercased, or the generic file icon when
 * the name has no usable extension. Used by the staging rows and the re-send file summary.
 */
export function fileBadge(name: string): ReactNode {
  const dot = name.lastIndexOf('.')
  const ext = dot > 0 ? name.slice(dot + 1) : ''
  if (ext.length >= 1 && ext.length <= 4) return ext.toUpperCase()
  return (
    <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
      <path d="M14 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V9Z" />
      <path d="M14 3v6h5" />
    </svg>
  )
}
