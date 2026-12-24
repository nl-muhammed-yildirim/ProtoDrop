import { describe, expect, it } from 'vitest'

import { downloadPlatform } from './albumDownload'

const IPHONE = 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
const MAC = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Safari/605.1.15'
const ANDROID = 'Mozilla/5.0 (Linux; Android 14; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36'
const WINDOWS = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36'

describe('downloadPlatform (US-037-03)', () => {
  it('iPhone Safari is ios', () => expect(downloadPlatform({ userAgent: IPHONE, maxTouchPoints: 5 })).toBe('ios'))
  it('iPadOS sending a Mac UA with touch is ios', () => expect(downloadPlatform({ userAgent: MAC, maxTouchPoints: 5 })).toBe('ios'))
  it('a real Mac without touch is other', () => expect(downloadPlatform({ userAgent: MAC, maxTouchPoints: 0 })).toBe('other'))
  it('Android Chrome is android', () => expect(downloadPlatform({ userAgent: ANDROID, maxTouchPoints: 5 })).toBe('android'))
  it('Windows Chrome is other', () => expect(downloadPlatform({ userAgent: WINDOWS, maxTouchPoints: 0 })).toBe('other'))
})
