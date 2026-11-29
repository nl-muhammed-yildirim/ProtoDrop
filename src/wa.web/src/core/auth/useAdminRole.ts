import { useCallback, useEffect, useRef, useState } from 'react'

import { API_BASE } from '../config/apiBase'
import { getTraceParent } from '../traceparent'

const RETRY_AFTER_MS = 60_000 // the auth rate limiter's window; not a product limit

/**
 * T-060-02-01 (EC-060-2.2, TA-9.2): the server's additive `role` on GET /auth/me is exactly "superadmin" or
 * "operator" for staff and absent otherwise. Strict equality, nothing else counts.
 */
export function isAdminRole(role: unknown): boolean {
  return role === 'superadmin' || role === 'operator'
}

/**
 * Lazy, single-flight "is this signed-in user staff?" probe for the account menu's Admin link (cosmetic only: the
 * server's AdminGate and AdminShell stay the authority). `load()` is called from the avatar click, never on render.
 * The caller must key the component that uses this hook by `userId`, so a sign-out or user switch unmounts it, drops
 * the answer and aborts the request. Admin is true only for a 2xx body whose userId equals `userId` and whose role
 * passes {@link isAdminRole}; everything else (pending, errors, wrong user, unknown role) is false. Nothing is
 * persisted. A failure may be retried on a later `load()`, at least 60 s after it (the auth rate limiter window).
 */
export function useAdminRole(userId: string): { isAdmin: boolean; load: () => void } {
  const [isAdmin, setIsAdmin] = useState(false)
  const status = useRef<'idle' | 'pending' | 'settled'>('idle')
  const retryAt = useRef(0)
  const controller = useRef<AbortController | null>(null)

  // An abort (unmount, user switch, StrictMode replay) releases single-flight without the retry backoff, but only for
  // the run that is still current: an older aborted run must not reset a newer one.
  const release = useCallback((ac: AbortController) => {
    if (controller.current !== ac) return
    controller.current = null
    status.current = 'idle'
  }, [])

  useEffect(() => () => {
    const ac = controller.current
    if (!ac) return
    ac.abort()
    release(ac)
  }, [release])

  const load = useCallback(() => {
    if (status.current !== 'idle' || Date.now() < retryAt.current) return
    status.current = 'pending'
    const ac = new AbortController()
    controller.current = ac
    const run = async () => {
      try {
        const res = await fetch(`${API_BASE}/auth/me`, { credentials: 'include', headers: { traceparent: getTraceParent() }, signal: ac.signal })
        if (!res.ok) throw new Error('me failed')
        const body = (await res.json()) as { userId?: unknown; role?: unknown } | null
        if (ac.signal.aborted) return release(ac)
        status.current = 'settled'
        setIsAdmin(body?.userId === userId && isAdminRole(body?.role))
      } catch {
        if (ac.signal.aborted) return release(ac)
        status.current = 'idle'
        retryAt.current = Date.now() + RETRY_AFTER_MS
      }
    }
    void run()
  }, [userId, release])

  return { isAdmin, load }
}
