import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'

import type { Page } from '@playwright/test'

/**
 * Trusted drag events via CDP: a synthetic `drop` hides the missing dragover cancel that stops a real browser firing drop,
 * and only a trusted drop carries real file-system entries (a dropped folder is walked through them).
 * `paths` may name files and folders; they become the drop's `files`.
 */
export async function drag(page: Page, x: number, y: number, paths: string[], types: Array<'dragEnter' | 'dragOver' | 'drop'>): Promise<void> {
  const cdp = await page.context().newCDPSession(page)
  for (const type of types) await cdp.send('Input.dispatchDragEvent', { type, x, y, data: { items: [], files: paths, dragOperationsMask: 1 } })
  await cdp.detach()
}

/** Centre of the first element matching `selector`, in viewport coordinates. */
export async function centre(page: Page, selector: string): Promise<{ x: number; y: number }> {
  const box = await page.locator(selector).boundingBox()
  if (!box) throw new Error(`no box for ${selector}`)
  return { x: box.x + box.width / 2, y: box.y + box.height / 2 }
}

interface TempTree {
  /** Absolute path of a key of the tree, or of the root with `''`. */
  path(rel: string): string
  /** Removes the whole tree (idempotent). */
  cleanup(): void
}

/**
 * Builds a real temp tree: keys are relative paths with `/`, a string value is a file with that content, `null` an empty directory.
 * Parent directories are created as needed.
 */
export function makeTree(tree: Record<string, string | null>): TempTree {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'protodrop-tree-'))
  const resolve = (rel: string): string => path.join(root, ...rel.split('/').filter(Boolean))
  for (const [rel, content] of Object.entries(tree)) {
    const target = resolve(rel)
    if (content === null) {
      fs.mkdirSync(target, { recursive: true })
    } else {
      fs.mkdirSync(path.dirname(target), { recursive: true })
      fs.writeFileSync(target, content)
    }
  }
  return {
    path: resolve,
    cleanup: () => { fs.rmSync(root, { recursive: true, force: true }) },
  }
}
