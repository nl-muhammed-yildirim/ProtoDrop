/**
 * US-025-02 (UI-Reference §4.4): copy text to the clipboard — navigator.clipboard first, then the temporary
 * textarea + execCommand fallback for non-secure contexts. Resolves true when the copy succeeded.
 */
export async function copyText(text: string): Promise<boolean> {
  let ok = false
  try {
    await navigator.clipboard.writeText(text)
    ok = true
  } catch {
    const ta = document.createElement('textarea')
    ta.value = text
    ta.style.position = 'fixed'
    ta.style.opacity = '0'
    document.body.appendChild(ta)
    ta.select()
    try {
      ok = document.execCommand('copy')
    } catch {
      ok = false
    } finally {
      document.body.removeChild(ta)
    }
  }
  return ok
}
