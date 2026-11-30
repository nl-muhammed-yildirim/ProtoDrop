import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'

import DropZone, { collectFiles, pastedImages } from './DropZone'
function file(name: string, size = 0): File { return new File(['a'.repeat(size)], name, { type: 'application/octet-stream', lastModified: 1 }) }

describe('collectFiles', () => {
  it('stages every dropped file in drop order with correct names and sizes', () => {
    const a = file('a.bin', 3)
    const b = file('b.txt', 7)
    expect(collectFiles([a, b])).toEqual([
      { name: 'a.bin', size: 3, file: a },
      { name: 'b.txt', size: 7, file: b },
    ])
  })

  it('keeps a 0-byte file (EC-001-3)', () => {
    const z = file('z.dat', 0)
    expect(collectFiles([z])).toEqual([{ name: 'z.dat', size: 0, file: z }])
  })

  it('an empty drop is empty', () => {
    expect(collectFiles([])).toEqual([])
  })
})

describe('pastedImages', () => {
  it('stages a pasted image as one entry named pasted-image.png (AC-001-3)', () => {
    const clip = file('clip.png', 512)
    const result = pastedImages([{ type: 'image/png', getAsFile: () => clip }])
    expect(result).toEqual([{ name: 'pasted-image.png', size: 512, file: clip }])
  })

  it('ignores non-image clipboard slots', () => {
    const result = pastedImages([{ type: 'text/plain', getAsFile: () => file('t.txt', 8) }])
    expect(result).toEqual([])
  })

  it('ignores image slots without a usable File', () => {
    const result = pastedImages([{ type: 'image/png' }])
    expect(result).toEqual([])
  })

  it('empty clipboard yields nothing', () => {
    expect(pastedImages([])).toEqual([])
  })
})

describe('DropZone markup', () => {
  it('renders the drop zone with the required ARIA and copy (UI §4.1)', () => {
    const html = renderToStaticMarkup(<DropZone />)
    expect(html).toContain('role="button"')
    expect(html).toContain('aria-label="Upload files"')
    expect(html).toContain('<h1 class="dz-title">Send your files.</h1>')
  })

  it('renders the file picker with multiple and its own aria label', () => {
    const html = renderToStaticMarkup(<DropZone />)
    expect(html).toContain('type="file"')
    expect(html).toContain('multiple=""')
    expect(html).toContain('aria-label="Upload files"')
  })

  it('shows a visible Choose files button; the input is any-file and multiple (FR-017-2, D-1: no accept)', () => {
    const html = renderToStaticMarkup(<DropZone />)
    expect(html).toMatch(/class="btn-primary dz-button"[^>]*>Choose files</)
    const input = html.match(/<input[^>]*>/)?.[0] ?? ''
    expect(input).toContain('multiple=""')
    expect(input).not.toContain('accept=')
  })
})
