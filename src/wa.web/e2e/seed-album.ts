import { expect } from '@playwright/test'
import type { APIRequestContext } from '@playwright/test'
import crypto from 'node:crypto'

import { API_BASE, uploadStagingBlob } from './seed-transfer'
import { getFeatureFlag, setFeatureFlag, setUserPlan } from './sql'

/**
 * T-037-01-02 (F-ALB-004): album seeding through the real local API — signup, pro plan (SQL), create album, owner contribution
 * draft, staging blobs in Azurite, finalize. Same harness style as seed-transfer.ts; no public seed endpoint exists.
 */

/** A valid 1×1 PNG: passes the server's PNG magic-byte sniff for thumbnails (D-39). */
export const PNG_1X1 = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64')
const ALBUMS_GATE = 'feature.albums' // FeatureGates.Albums

export interface SeedAlbumFile { name: string; contentType: string; bytes: Buffer; thumb?: Buffer }
export interface SeededAlbum { albumId: string; linkId: string; items: Array<{ id: string; name: string; contentType: string }> }

/** Turns the albums gate on (if off), waits out the flag cache, and returns a function that restores the earlier value. */
export async function enableAlbumsGate(api: APIRequestContext): Promise<() => Promise<void>> {
  const prior = await getFeatureFlag(ALBUMS_GATE)
  if (prior === null) throw new Error('seed: FeatureFlag row missing, run the migrations')
  const on = prior.trim().toLowerCase() === 'true'
  if (!on) await setFeatureFlag(ALBUMS_GATE, 'true')
  await expect
    .poll(async () => {
      const res = await api.get(`${API_BASE}/api/v1/features`)
      if (!res.ok()) return false
      return ((await res.json()) as Record<string, boolean>)[ALBUMS_GATE] === true
    }, { timeout: 60_000, intervals: [2_000] })
    .toBe(true)
  return async () => {
    if (!on) await setFeatureFlag(ALBUMS_GATE, prior)
  }
}

async function expectStatus(res: Awaited<ReturnType<APIRequestContext['post']>>, step: string, status: number): Promise<void> {
  if (res.status() !== status) throw new Error(`seed: ${step} failed — ${res.status()} ${await res.text()}`)
}

/** Signup → pro plan (SQL) → POST /albums → contribution draft → staging blobs → finalize → public items list (grid order). */
export async function seedAlbum(api: APIRequestContext, title: string, files: SeedAlbumFile[]): Promise<SeededAlbum> {
  const signup = await api.post(`${API_BASE}/api/v1/auth/signup`, {
    data: { email: `album-e2e-${crypto.randomUUID()}@example.com`, password: `Pw-${crypto.randomUUID()}` },
  })
  if (signup.status() >= 300) throw new Error(`seed: signup failed — ${signup.status()} ${await signup.text()}`)
  const { sessionToken, userId } = (await signup.json()) as { sessionToken: string; userId: string }
  await setUserPlan(userId, 'pro')
  const headers = { cookie: `wa.session=${sessionToken}` }

  const created = await api.post(`${API_BASE}/api/v1/albums`, { headers, data: { title } })
  await expectStatus(created, 'create album', 201)
  const { id, linkId } = (await created.json()) as { id: string; linkId: string }

  const draftRes = await api.post(`${API_BASE}/api/v1/albums/${id}/contributions/draft`, {
    headers,
    data: { files: files.map((f) => ({ name: f.name, sizeBytes: f.bytes.byteLength, contentType: f.contentType })) },
  })
  await expectStatus(draftRes, 'contribution draft', 201)
  const draft = (await draftRes.json()) as { draftId: string; files: Array<{ fileId: string; thumbFileId?: string }> }

  for (let i = 0; i < files.length; i++) {
    const f = files[i]
    const slot = draft.files[i]
    await uploadStagingBlob(`${draft.draftId}/f/${slot.fileId}`, f.bytes, f.contentType)
    if (f.thumb && slot.thumbFileId) await uploadStagingBlob(`${draft.draftId}/f/${slot.thumbFileId}`, f.thumb, 'image/png')
  }

  const fin = await api.post(`${API_BASE}/api/v1/albums/${id}/contributions/draft/${draft.draftId}/finalize`, {
    headers: { ...headers, 'Idempotency-Key': crypto.randomUUID() },
    data: {
      files: files.map((f, i) => ({
        fileId: draft.files[i].fileId,
        name: f.name,
        sizeBytes: f.bytes.byteLength,
        contentType: f.contentType,
        retries: 0,
        ...(f.thumb && draft.files[i].thumbFileId ? { thumbFileId: draft.files[i].thumbFileId } : {}),
      })),
    },
  })
  await expectStatus(fin, 'finalize', 201)

  const list = await api.get(`${API_BASE}/api/v1/public/albums/${linkId}/items`)
  await expectStatus(list, 'list items', 200)
  const body = (await list.json()) as { items?: Array<{ id: string; name: string; contentType: string }> } | Array<{ id: string; name: string; contentType: string }>
  const items = Array.isArray(body) ? body : (body.items ?? [])
  return { albumId: id, linkId, items: items.map(({ id: itemId, name, contentType }) => ({ id: itemId, name, contentType })) }
}
