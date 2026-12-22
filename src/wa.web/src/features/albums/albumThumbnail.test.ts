// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { stagedHandles } from '../../core/upload/UploadEngine'
import { makeThumbnail, thumbSize, uploadThumbnails } from './albumThumbnail'
import type { Frame, ThumbDeps } from './albumThumbnail'

const frame = (width: number, height: number, release = vi.fn()): Frame => ({ source: {} as CanvasImageSource, width, height, release })
const blobOf = (size: number): Blob => new Blob([new Uint8Array(size)], { type: 'image/jpeg' })

function deps(over: Partial<ThumbDeps> = {}): ThumbDeps {
  return {
    decodeImage: async () => frame(1200, 600),
    decodeVideoFrame: async () => frame(1920, 1080),
    encode: async () => blobOf(1000),
    ...over,
  }
}

afterEach(() => stagedHandles.clear())

describe('thumbSize (US-036-02, D-39)', () => {
  it.each([
    [1200, 600, 300, 150],
    [600, 1200, 150, 300],
    [3000, 3000, 300, 300],
    [200, 100, 200, 100], // never upscaled
    [10000, 1, 300, 1], // a very thin picture keeps one pixel
  ])('%i x %i -> %i x %i', (w, h, ew, eh) => {
    expect(thumbSize(w, h)).toEqual({ width: ew, height: eh })
  })

  it('an empty picture has no size', () => {
    expect(thumbSize(0, 0)).toEqual({ width: 0, height: 0 })
  })
})

describe('makeThumbnail', () => {
  it('draws an image at the scaled size and returns the JPEG', async () => {
    const encode = vi.fn(async () => blobOf(1000))
    const out = await makeThumbnail(new File(['x'], 'a.png', { type: 'image/png' }), 5000, deps({ encode }))
    expect(out?.size).toBe(1000)
    expect(encode).toHaveBeenCalledWith(expect.anything(), 300, 150, 0.8)
  })

  it('uses the video decoder for a video', async () => {
    const decodeVideoFrame = vi.fn(async () => frame(1920, 1080))
    await makeThumbnail(new File(['x'], 'a.mp4', { type: 'video/mp4' }), 5000, deps({ decodeVideoFrame }))
    expect(decodeVideoFrame).toHaveBeenCalled()
  })

  it('retries at a lower quality, then gives up when still over the maximum', async () => {
    const encode = vi.fn(async (...[,,,]: [unknown, number, number, number]) => blobOf(6000))
    expect(await makeThumbnail(new File(['x'], 'a.png', { type: 'image/png' }), 5000, deps({ encode }))).toBeNull()
    expect(encode.mock.calls.map((c) => c[3])).toEqual([0.8, 0.6])
  })

  it('a smaller second try is used', async () => {
    const sizes = [6000, 4000]
    const out = await makeThumbnail(new File(['x'], 'a.png', { type: 'image/png' }), 5000, deps({ encode: async () => blobOf(sizes.shift()!) }))
    expect(out?.size).toBe(4000)
  })

  it('returns null for another type without decoding', async () => {
    const decodeImage = vi.fn()
    expect(await makeThumbnail(new File(['x'], 'a.pdf', { type: 'application/pdf' }), 5000, deps({ decodeImage }))).toBeNull()
    expect(decodeImage).not.toHaveBeenCalled()
  })

  it('never rejects and frees the frame when drawing fails', async () => {
    const release = vi.fn()
    const out = await makeThumbnail(new File(['x'], 'a.png', { type: 'image/png' }), 5000, deps({
      decodeImage: async () => frame(10, 10, release),
      encode: async () => { throw new Error('boom') },
    }))
    expect(out).toBeNull()
    expect(release).toHaveBeenCalled()
  })

  it('returns null where the browser has no image decoding (jsdom)', async () => {
    expect(await makeThumbnail(new File(['x'], 'a.png', { type: 'image/png' }), 5000)).toBeNull()
  })
})

describe('uploadThumbnails', () => {
  const minted = { thumbMaxBytes: 5000 }
  const row = (stagedId: string, fileId: string, done = true) => ({
    stagedId, fileId, done, minted: { fileId, thumbFileId: `t-${fileId}`, thumbUploadUrl: `https://blob.example/${fileId}` },
  })

  it('uploads one thumbnail per finished image and names it by fileId', async () => {
    stagedHandles.set('s1', new File(['x'], 'a.png', { type: 'image/png' }))
    stagedHandles.set('s2', new File(['x'], 'b.pdf', { type: 'application/pdf' }))
    stagedHandles.set('s3', new File(['x'], 'c.png', { type: 'image/png' }))
    const upload = vi.fn(async () => undefined)
    const out = await uploadThumbnails([row('s1', 'f1'), row('s2', 'f2'), row('s3', 'f3', false)], minted, deps(), upload)
    expect(out).toEqual({ f1: 't-f1' })
    expect(upload).toHaveBeenCalledTimes(1)
    expect(upload).toHaveBeenCalledWith('https://blob.example/f1', expect.any(Blob))
  })

  it('leaves a row out when its upload fails, and never rejects', async () => {
    stagedHandles.set('s1', new File(['x'], 'a.png', { type: 'image/png' }))
    stagedHandles.set('s2', new File(['x'], 'b.png', { type: 'image/png' }))
    const upload = vi.fn(async (url: string) => { if (url.endsWith('f1')) throw new Error('403') })
    expect(await uploadThumbnails([row('s1', 'f1'), row('s2', 'f2')], minted, deps(), upload)).toEqual({ f2: 't-f2' })
  })

  it('does nothing without the server maximum', async () => {
    stagedHandles.set('s1', new File(['x'], 'a.png', { type: 'image/png' }))
    const upload = vi.fn()
    expect(await uploadThumbnails([row('s1', 'f1')], {}, deps(), upload)).toEqual({})
    expect(upload).not.toHaveBeenCalled()
  })
})
