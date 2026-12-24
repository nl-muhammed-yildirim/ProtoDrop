/** US-037-03 (FR-037-3): the coarse platform of a Download tap, for album_download. Only this enum leaves the browser, never the UA. */
export type DownloadPlatform = 'ios' | 'android' | 'other'

export function downloadPlatform(nav: Pick<Navigator, 'userAgent' | 'maxTouchPoints'> = navigator): DownloadPlatform {
  if (/android/i.test(nav.userAgent)) return 'android'
  if (/iPad|iPhone|iPod/.test(nav.userAgent) || (/Macintosh/.test(nav.userAgent) && nav.maxTouchPoints > 1)) return 'ios' // iPadOS sends a Mac UA
  return 'other'
}
