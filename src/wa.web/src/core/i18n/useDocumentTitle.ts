import { useEffect } from 'react'

import i18n from './init'

export const BRAND_NAME = 'ProtoDrop'

/** '{page} - ProtoDrop'. Resolved with NO interpolation values: a tab title never carries user data (AC-060-3.3). */
export function formatDocumentTitle(key: string): string {
  return `${i18n.t(key)} - ${BRAND_NAME}`
}

/** Writes document.title now and on every language switch (EC-060-3.1). Cleanup unsubscribes only — the next owner writes the title. */
export function useDocumentTitle(key: string): void {
  useEffect(() => {
    const apply = () => { document.title = formatDocumentTitle(key) }
    apply()
    i18n.on('languageChanged', apply)
    return () => { i18n.off('languageChanged', apply) }
  }, [key])
}

/** Null-rendering wrapper for class components (AppErrorBoundary). */
export function DocumentTitle({ titleKey }: { titleKey: string }): null {
  useDocumentTitle(titleKey)
  return null
}
