import { BlockBlobClient } from '@azure/storage-blob'

import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { stagedHandles } from '../../core/upload/UploadEngine'
import type { UploadedRow } from '../landing/draftSubmission'

/**
 * US-036-02 (D-39): the uploader's browser makes the grid thumbnail, so the server never decodes an untrusted image. A thumbnail is best
 * effort: any failure leaves the row without one (the grid then shows the file icon) and never blocks the original. The server checks
 * the size and the type again at finalize; the client byte limit comes from the draft response, never from a literal here.
 */

const THUMB_EDGE_PX = 300
const THUMB_TYPE = 'image/jpeg'
const THUMB_QUALITIES = [0.8, 0.6]
const VIDEO_FRAME_TIMEOUT_MS = 5000

/** A decoded picture to draw: the source plus its natural size. `release` frees it. */
export interface Frame {
  source: CanvasImageSource
  width: number
  height: number
  release: () => void
}

/** The browser calls behind `makeThumbnail`, injectable so the scale and size rules are testable without a canvas. */
export interface ThumbDeps {
  decodeImage: (file: Blob) => Promise<Frame>
  decodeVideoFrame: (file: Blob) => Promise<Frame>
  /** Draws the frame at the given size and encodes it as JPEG at the given quality; null when the browser cannot encode. */
  encode: (frame: Frame, width: number, height: number, quality: number) => Promise<Blob | null>
}

/** The size of the thumbnail: the longest side at most 300 px, the aspect kept, never upscaled. */
export function thumbSize(width: number, height: number): { width: number; height: number } {
  const longest = Math.max(width, height)
  if (!(longest > 0)) return { width: 0, height: 0 }
  const scale = Math.min(1, THUMB_EDGE_PX / longest)
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) }
}

const defaultDeps: ThumbDeps = {
  async decodeImage(file) {
    const bitmap = await createImageBitmap(file)
    return { source: bitmap, width: bitmap.width, height: bitmap.height, release: () => bitmap.close() }
  },
  decodeVideoFrame(file) {
    return new Promise<Frame>((resolve, reject) => {
      const url = URL.createObjectURL(file)
      const video = document.createElement('video')
      const done = (fn: () => void): void => {
        clearTimeout(timer)
        video.removeAttribute('src')
        fn()
      }
      const timer = setTimeout(() => { URL.revokeObjectURL(url); done(() => reject(new Error('video frame timeout'))) }, VIDEO_FRAME_TIMEOUT_MS)
      video.muted = true
      video.preload = 'metadata'
      video.playsInline = true
      video.onerror = () => { URL.revokeObjectURL(url); done(() => reject(new Error('video error'))) }
      video.onloadedmetadata = () => { video.currentTime = Number.isFinite(video.duration) ? Math.min(0.1, video.duration / 2) : 0 } // a seek makes the browser decode a frame
      video.onseeked = () => {
        done(() => resolve({ source: video, width: video.videoWidth, height: video.videoHeight, release: () => URL.revokeObjectURL(url) }))
      }
      video.src = url
    })
  },
  async encode(frame, width, height, quality) {
    const canvas = document.createElement('canvas')
    canvas.width = width
    canvas.height = height
    const ctx = canvas.getContext('2d')
    if (!ctx) return null
    ctx.drawImage(frame.source, 0, 0, width, height)
    return new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, THUMB_TYPE, quality))
  },
}

/**
 * Makes the thumbnail of an image or a video (the first frame). Resolves with a JPEG of at most `maxBytes`, or null for any other
 * type, when the result stays too big, and on any error. Never rejects.
 */
export async function makeThumbnail(file: Blob, maxBytes: number, deps: ThumbDeps = defaultDeps): Promise<Blob | null> {
  const kind = file.type.startsWith('image/') ? 'image' : file.type.startsWith('video/') ? 'video' : null
  if (kind === null) return null
  let frame: Frame | null = null
  try {
    frame = await (kind === 'image' ? deps.decodeImage(file) : deps.decodeVideoFrame(file))
    const { width, height } = thumbSize(frame.width, frame.height)
    if (width === 0) return null
    for (const quality of THUMB_QUALITIES) {
      const blob = await deps.encode(frame, width, height, quality)
      if (blob && blob.size > 0 && blob.size <= maxBytes) return blob
    }
    return null
  } catch {
    return null
  } finally {
    try { frame?.release() } catch { /* nothing to free */ }
  }
}

interface MintedThumb { thumbFileId?: unknown; thumbUploadUrl?: unknown }

/** Puts one thumbnail blob at its minted staging URL; true when it landed. */
export type ThumbUploader = (url: string, blob: Blob) => Promise<void>

const putThumbnail: ThumbUploader = async (url, blob) => {
  const client = new BlockBlobClient(await toBrowserBlobUrl(url), undefined, { retryOptions: { maxTries: 1 } })
  await client.uploadData(blob, { blobHTTPHeaders: { blobContentType: THUMB_TYPE } })
}

/**
 * Makes and uploads the thumbnail of every row that reached its blob. Resolves with a map of fileId to thumbFileId for the rows whose
 * thumbnail landed (the finalize body names them); never rejects, and a failed row is left out (D-39).
 */
export async function uploadThumbnails(
  rows: UploadedRow[],
  minted: unknown,
  deps: ThumbDeps = defaultDeps,
  upload: ThumbUploader = putThumbnail,
): Promise<Record<string, string>> {
  const raw = (minted as { thumbMaxBytes?: unknown } | null)?.thumbMaxBytes
  const maxBytes = typeof raw === 'number' && raw > 0 ? raw : 0
  const result: Record<string, string> = {}
  if (maxBytes === 0) return result
  await Promise.all(rows.map(async (row) => {
    try {
      const file = stagedHandles.get(row.stagedId)
      const slot = row.minted as MintedThumb
      if (!row.done || !file || typeof slot.thumbFileId !== 'string' || typeof slot.thumbUploadUrl !== 'string') return
      const blob = await makeThumbnail(file, maxBytes, deps)
      if (!blob) return
      await upload(slot.thumbUploadUrl, blob)
      result[row.fileId] = slot.thumbFileId
    } catch {
      // The thumbnail is optional: the row simply has none.
    }
  }))
  return result
}
