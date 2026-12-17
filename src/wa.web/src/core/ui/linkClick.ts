/**
 * T-060-01-01 (EC-060-1.2): true only for a plain primary-button click with no modifier key.
 * Modified clicks (Ctrl/Cmd/Shift/Alt, middle button) must fall through to the browser's native
 * anchor behaviour (open in new tab/window); only plain clicks are turned into in-app navigation.
 */
export function isPlainLeftClick(e: {
  button: number
  metaKey: boolean
  ctrlKey: boolean
  shiftKey: boolean
  altKey: boolean
  defaultPrevented: boolean
}): boolean {
  return e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey && !e.defaultPrevented
}

/** T-064-05-02 (L-4): in-app navigation — the same pushState + popstate shape as `App.navigate` (the app has no router). */
export function navigateInApp(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}
