import { useEffect, useRef, useState } from 'react'
import type { ChangeEvent, FormEvent, KeyboardEvent, PointerEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import './declineStrings'
import './signPadStrings'
import { MAX_SIGNATURE_BYTES } from './documents'
import type { SignMethodWire } from './documents'

const DRAW_WIDTH = 300
const DRAW_HEIGHT = 150
const TYPE_WIDTH = 600
const TYPE_HEIGHT = 150
const UPLOAD_TYPES = ['image/png', 'image/jpeg', 'image/webp']
const INK = '#111111'
/** Fixed signature paper: the dark ink must stay legible in every theme, so the pad does not follow the theme tokens. */
export const PAD_PAPER = '#FFFFFF'

/** True when the browser hands out a 2d canvas context (EC-031-2: some privacy settings block it). */
function hasCanvas(): boolean {
  try {
    return document.createElement('canvas').getContext('2d') !== null
  } catch {
    return false
  }
}

function toPng(canvas: HTMLCanvasElement): Promise<Blob | null> {
  return new Promise((resolve) => canvas.toBlob((blob) => resolve(blob), 'image/png'))
}

/** Renders the typed name on an off-screen canvas as a PNG (FR-031-1, Type mode). */
function renderTyped(text: string): Promise<Blob | null> {
  const canvas = document.createElement('canvas')
  canvas.width = TYPE_WIDTH
  canvas.height = TYPE_HEIGHT
  const ctx = canvas.getContext('2d')
  if (!ctx) return Promise.resolve(null)
  ctx.fillStyle = INK
  ctx.font = `64px "Snell Roundhand", "Segoe Script", "Brush Script MT", cursive`
  ctx.textBaseline = 'middle'
  ctx.fillText(text, 16, TYPE_HEIGHT / 2, TYPE_WIDTH - 32)
  return toPng(canvas)
}

interface Props {
  /** Sends the image; resolves to an i18n key to show inline, or null when the parent took over the screen. */
  onSign: (method: SignMethodWire, image: Blob) => Promise<string | null>
  /** US-031-03: opens the decline dialog; the button is hidden when absent. */
  onDecline?: () => void
}

/**
 * US-031-01 (FR-031-1, AC-031-1/2, EC-031-2/3/4): the signature pad. Three tabs: Draw (canvas, pointer events), Type (live preview,
 * rendered to PNG on Sign) and Upload (PNG, JPEG or WebP up to 1 MB). One form: Enter in the Type field signs, so the keyboard is enough.
 */
export default function SignaturePad({ onSign, onDecline }: Props): ReactElement {
  const canvasOk = useRef(hasCanvas()).current
  const [mode, setMode] = useState<SignMethodWire>(canvasOk ? 'draw' : 'upload')
  const [hasStroke, setHasStroke] = useState(false)
  const [typed, setTyped] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [preview, setPreview] = useState<string | null>(null)
  const [fileError, setFileError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const drawing = useRef(false)
  const mounted = useRef(true)

  useEffect(() => () => { mounted.current = false }, [])
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview) }, [preview])

  const tabs: SignMethodWire[] = canvasOk ? ['draw', 'type', 'upload'] : ['upload']

  function point(e: PointerEvent<HTMLCanvasElement>): { x: number; y: number } {
    const rect = e.currentTarget.getBoundingClientRect()
    return { x: e.clientX - rect.left, y: e.clientY - rect.top }
  }

  function onPointerDown(e: PointerEvent<HTMLCanvasElement>): void {
    const ctx = e.currentTarget.getContext('2d')
    if (!ctx) return
    drawing.current = true
    e.currentTarget.setPointerCapture?.(e.pointerId)
    const { x, y } = point(e)
    ctx.strokeStyle = INK
    ctx.lineWidth = 2.5
    ctx.lineCap = 'round'
    ctx.lineJoin = 'round'
    ctx.beginPath()
    ctx.moveTo(x, y)
    ctx.lineTo(x + 0.01, y) // a tap leaves a dot
    ctx.stroke()
    setHasStroke(true)
  }

  function onPointerMove(e: PointerEvent<HTMLCanvasElement>): void {
    if (!drawing.current) return
    const ctx = e.currentTarget.getContext('2d')
    if (!ctx) return
    const { x, y } = point(e)
    ctx.lineTo(x, y)
    ctx.stroke()
  }

  function onPointerUp(): void {
    drawing.current = false
  }

  function clear(): void {
    const canvas = canvasRef.current
    canvas?.getContext('2d')?.clearRect(0, 0, DRAW_WIDTH, DRAW_HEIGHT)
    setHasStroke(false)
  }

  function onFile(e: ChangeEvent<HTMLInputElement>): void {
    const picked = e.target.files?.[0] ?? null
    setMessage(null)
    setFile(null)
    setPreview(null)
    setFileError(null)
    if (!picked) return
    if (picked.size > MAX_SIGNATURE_BYTES) { setFileError(i18n.t('documents.signPad.tooLarge')); return }
    if (!UPLOAD_TYPES.includes(picked.type)) { setFileError(i18n.t('documents.signPad.wrongType')); return }
    setFile(picked)
    if (typeof URL.createObjectURL === 'function') setPreview(URL.createObjectURL(picked))
  }

  const ready = mode === 'draw' ? hasStroke : mode === 'type' ? typed.trim().length > 0 : file !== null

  async function submit(e: FormEvent): Promise<void> {
    e.preventDefault()
    if (!ready || busy) return
    let image: Blob | null = null
    if (mode === 'draw' && canvasRef.current) image = await toPng(canvasRef.current)
    else if (mode === 'type') image = await renderTyped(typed.trim())
    else if (mode === 'upload') image = file
    if (!image) { setMessage(i18n.t('documents.signPad.failed')); return }

    setBusy(true)
    setMessage(null)
    const key = await onSign(mode, image)
    if (!mounted.current) return
    setBusy(false)
    if (key) setMessage(i18n.t(key))
  }

  function onTabKey(e: KeyboardEvent<HTMLDivElement>): void {
    const i = tabs.indexOf(mode)
    let next = i
    if (e.key === 'ArrowRight') next = (i + 1) % tabs.length
    else if (e.key === 'ArrowLeft') next = (i - 1 + tabs.length) % tabs.length
    else if (e.key === 'Home') next = 0
    else if (e.key === 'End') next = tabs.length - 1
    else return
    e.preventDefault()
    setMode(tabs[next])
    setMessage(null)
    document.getElementById(`sign-pad-tab-${tabs[next]}`)?.focus()
  }

  return (
    <form className="sign-pad" onSubmit={(e) => { void submit(e) }} aria-label={i18n.t('documents.signPad.label')}>
      <div role="tablist" aria-label={i18n.t('documents.signPad.label')} onKeyDown={onTabKey}>
        {tabs.map((t) => (
          <button key={t} id={`sign-pad-tab-${t}`} type="button" role="tab" className="btn-secondary" aria-selected={mode === t} aria-controls={`sign-pad-panel-${t}`} tabIndex={mode === t ? 0 : -1} onClick={() => { setMode(t); setMessage(null) }}>
            {i18n.t(`documents.signPad.${t}`)}
          </button>
        ))}
      </div>
      {!canvasOk && <p className="es-sub">{i18n.t('documents.signPad.noCanvas')}</p>}
      {mode === 'draw' && (
        <div role="tabpanel" id="sign-pad-panel-draw" aria-labelledby="sign-pad-tab-draw">
          <canvas
            ref={canvasRef}
            width={DRAW_WIDTH}
            height={DRAW_HEIGHT}
            aria-label={i18n.t('documents.signPad.label')}
            style={{ border: '1px solid var(--border)', background: PAD_PAPER, touchAction: 'none', maxWidth: '100%' }}
            onPointerDown={onPointerDown}
            onPointerMove={onPointerMove}
            onPointerUp={onPointerUp}
            onPointerCancel={onPointerUp}
          />
          <button type="button" className="btn-secondary" onClick={clear}>{i18n.t('documents.signPad.clear')}</button>
        </div>
      )}
      {mode === 'type' && (
        <div role="tabpanel" id="sign-pad-panel-type" aria-labelledby="sign-pad-tab-type">
          <label>
            {i18n.t('documents.signPad.typeLabel')}
            <input className="input" type="text" value={typed} autoComplete="off" onChange={(e) => setTyped(e.target.value)} />
          </label>
          <p aria-hidden="true" style={{ fontFamily: '"Snell Roundhand", "Segoe Script", "Brush Script MT", cursive', fontSize: '2rem' }}>{typed}</p>
        </div>
      )}
      {mode === 'upload' && (
        <div role="tabpanel" id="sign-pad-panel-upload" aria-labelledby="sign-pad-tab-upload">
          <label>
            {i18n.t('documents.signPad.uploadLabel')}
            <input className="input" type="file" accept="image/png,image/jpeg,image/webp" onChange={onFile} aria-invalid={fileError ? true : undefined} />
          </label>
          {fileError && <p className="field-error" role="alert">{fileError}</p>}
          {preview && <img src={preview} alt="" style={{ maxWidth: '100%', maxHeight: DRAW_HEIGHT }} />}
        </div>
      )}
      {message && <p className="field-error" role="alert">{message}</p>}
      <button type="submit" className="btn-primary es-action" disabled={!ready || busy}>
        {busy ? i18n.t('documents.signPad.signing') : i18n.t('documents.signPad.sign')}
      </button>
      {onDecline && <button type="button" className="au-ghost-btn es-action" disabled={busy} onClick={onDecline}>{i18n.t('documents.decline.button')}</button>}
    </form>
  )
}
