/**
 * T-033-01: final-document strings, kept out of the eager i18n bundle (TA-8.4 landing budget). FinalDocumentButton and
 * DocumentTrackingPage import this module, and that page is lazy, so the strings load with it only.
 */
import i18n from '../../core/i18n/init'

export const FINAL_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.final.download": "Download final",
    "documents.final.preparing": "Preparing…",
    "documents.final.preparingNote": "Your final document is being prepared — we'll email it.",
    "documents.final.expired": "Expired",
    "documents.final.expiredNote": "The final document has expired.",
    "documents.final.failed": "Could not get the final document. Try again."
  },
  "nl": {
    "documents.final.download": "Definitieve versie downloaden",
    "documents.final.preparing": "Voorbereiden…",
    "documents.final.preparingNote": "Je definitieve document wordt voorbereid — we mailen het naar je.",
    "documents.final.expired": "Verlopen",
    "documents.final.expiredNote": "Het definitieve document is verlopen.",
    "documents.final.failed": "Het definitieve document kon niet worden opgehaald. Probeer het opnieuw."
  },
  "fr": {
    "documents.final.download": "Télécharger le document final",
    "documents.final.preparing": "Préparation…",
    "documents.final.preparingNote": "Votre document final est en préparation — nous vous l'enverrons par e-mail.",
    "documents.final.expired": "Expiré",
    "documents.final.expiredNote": "Le document final a expiré.",
    "documents.final.failed": "Impossible d'obtenir le document final. Réessayez."
  },
  "de": {
    "documents.final.download": "Fertiges Dokument herunterladen",
    "documents.final.preparing": "Wird vorbereitet…",
    "documents.final.preparingNote": "Dein fertiges Dokument wird vorbereitet — wir senden es dir per E-Mail.",
    "documents.final.expired": "Abgelaufen",
    "documents.final.expiredNote": "Das fertige Dokument ist abgelaufen.",
    "documents.final.failed": "Das fertige Dokument konnte nicht abgerufen werden. Versuche es erneut."
  },
  "es": {
    "documents.final.download": "Descargar documento final",
    "documents.final.preparing": "Preparando…",
    "documents.final.preparingNote": "Tu documento final se está preparando — te lo enviaremos por correo.",
    "documents.final.expired": "Caducado",
    "documents.final.expiredNote": "El documento final ha caducado.",
    "documents.final.failed": "No se pudo obtener el documento final. Inténtalo de nuevo."
  },
  "it": {
    "documents.final.download": "Scarica il documento finale",
    "documents.final.preparing": "Preparazione…",
    "documents.final.preparingNote": "Il tuo documento finale è in preparazione — te lo invieremo via e-mail.",
    "documents.final.expired": "Scaduto",
    "documents.final.expiredNote": "Il documento finale è scaduto.",
    "documents.final.failed": "Impossibile ottenere il documento finale. Riprova."
  },
  "pt": {
    "documents.final.download": "Transferir documento final",
    "documents.final.preparing": "A preparar…",
    "documents.final.preparingNote": "O seu documento final está a ser preparado — enviaremos por e-mail.",
    "documents.final.expired": "Expirado",
    "documents.final.expiredNote": "O documento final expirou.",
    "documents.final.failed": "Não foi possível obter o documento final. Tente novamente."
  },
  "tr": {
    "documents.final.download": "Son belgeyi indir",
    "documents.final.preparing": "Hazırlanıyor…",
    "documents.final.preparingNote": "Son belgeniz hazırlanıyor — size e-posta ile göndereceğiz.",
    "documents.final.expired": "Süresi doldu",
    "documents.final.expiredNote": "Son belgenin süresi doldu.",
    "documents.final.failed": "Son belge alınamadı. Tekrar deneyin."
  }
}

for (const [lng, bundle] of Object.entries(FINAL_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
