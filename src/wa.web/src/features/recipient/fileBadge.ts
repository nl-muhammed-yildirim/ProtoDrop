/** D9 (T-063-02-01): upper-cased 1-4 char alphanumeric extension for the row badge, or null when there is none (falls back to the icon). */
export function fileBadge(name: string): string | null {
  if (name.lastIndexOf('.') <= 0) return null
  const match = /\.([a-z0-9]{1,4})$/i.exec(name)
  return match ? match[1].toUpperCase() : null
}
