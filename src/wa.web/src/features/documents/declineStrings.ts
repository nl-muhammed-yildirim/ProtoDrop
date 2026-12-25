/**
 * T-031-03: decline strings, kept out of the eager i18n bundle (TA-8.4 landing budget). SignaturePad, DeclineDialog and
 * DocumentTrackingPage import this module, and those pages are lazy, so the strings load with them only.
 */
import i18n from '../../core/i18n/init'

export const DECLINE_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.decline.button": "Decline",
    "documents.decline.title": "Decline this document?",
    "documents.decline.body": "The sender will see that you declined. This can't be undone.",
    "documents.decline.reasonLabel": "Reason (optional)",
    "documents.decline.confirm": "Confirm decline",
    "documents.decline.busy": "Declining…",
    "documents.decline.cancel": "Cancel",
    "documents.decline.failed": "Couldn't decline — try again.",
    "documents.decline.tooLong": "Keep the reason to {{max}} characters.",
    "documents.decline.trackReason": "Reason: {{reason}}",
    "documents.decline.trackNoReason": "Reason: —"
  },
  "nl": {
    "documents.decline.button": "Weigeren",
    "documents.decline.title": "Dit document weigeren?",
    "documents.decline.body": "De afzender ziet dat je hebt geweigerd. Dit kan niet ongedaan worden gemaakt.",
    "documents.decline.reasonLabel": "Reden (optioneel)",
    "documents.decline.confirm": "Weigering bevestigen",
    "documents.decline.busy": "Bezig met weigeren…",
    "documents.decline.cancel": "Annuleren",
    "documents.decline.failed": "Weigeren is niet gelukt. Probeer het opnieuw.",
    "documents.decline.tooLong": "Houd de reden binnen {{max}} tekens.",
    "documents.decline.trackReason": "Reden: {{reason}}",
    "documents.decline.trackNoReason": "Reden: —"
  },
  "fr": {
    "documents.decline.button": "Refuser",
    "documents.decline.title": "Refuser ce document ?",
    "documents.decline.body": "L'expéditeur verra que vous avez refusé. Cette action est irréversible.",
    "documents.decline.reasonLabel": "Motif (facultatif)",
    "documents.decline.confirm": "Confirmer le refus",
    "documents.decline.busy": "Refus en cours…",
    "documents.decline.cancel": "Annuler",
    "documents.decline.failed": "Le refus n'a pas abouti. Réessayez.",
    "documents.decline.tooLong": "Limitez le motif à {{max}} caractères.",
    "documents.decline.trackReason": "Motif : {{reason}}",
    "documents.decline.trackNoReason": "Motif : —"
  },
  "es": {
    "documents.decline.button": "Rechazar",
    "documents.decline.title": "¿Rechazar este documento?",
    "documents.decline.body": "El remitente verá que lo has rechazado. No se puede deshacer.",
    "documents.decline.reasonLabel": "Motivo (opcional)",
    "documents.decline.confirm": "Confirmar rechazo",
    "documents.decline.busy": "Rechazando…",
    "documents.decline.cancel": "Cancelar",
    "documents.decline.failed": "No se pudo rechazar. Inténtalo de nuevo.",
    "documents.decline.tooLong": "Limita el motivo a {{max}} caracteres.",
    "documents.decline.trackReason": "Motivo: {{reason}}",
    "documents.decline.trackNoReason": "Motivo: —"
  },
  "pt": {
    "documents.decline.button": "Recusar",
    "documents.decline.title": "Recusar este documento?",
    "documents.decline.body": "O remetente verá que você recusou. Isso não pode ser desfeito.",
    "documents.decline.reasonLabel": "Motivo (opcional)",
    "documents.decline.confirm": "Confirmar recusa",
    "documents.decline.busy": "Recusando…",
    "documents.decline.cancel": "Cancelar",
    "documents.decline.failed": "Não foi possível recusar. Tente novamente.",
    "documents.decline.tooLong": "Limite o motivo a {{max}} caracteres.",
    "documents.decline.trackReason": "Motivo: {{reason}}",
    "documents.decline.trackNoReason": "Motivo: —"
  },
  "it": {
    "documents.decline.button": "Rifiuta",
    "documents.decline.title": "Rifiutare questo documento?",
    "documents.decline.body": "Il mittente vedrà che hai rifiutato. L'azione non può essere annullata.",
    "documents.decline.reasonLabel": "Motivo (facoltativo)",
    "documents.decline.confirm": "Conferma il rifiuto",
    "documents.decline.busy": "Rifiuto in corso…",
    "documents.decline.cancel": "Annulla",
    "documents.decline.failed": "Impossibile rifiutare. Riprova.",
    "documents.decline.tooLong": "Limita il motivo a {{max}} caratteri.",
    "documents.decline.trackReason": "Motivo: {{reason}}",
    "documents.decline.trackNoReason": "Motivo: —"
  },
  "de": {
    "documents.decline.button": "Ablehnen",
    "documents.decline.title": "Dieses Dokument ablehnen?",
    "documents.decline.body": "Der Absender sieht, dass Sie abgelehnt haben. Das lässt sich nicht rückgängig machen.",
    "documents.decline.reasonLabel": "Grund (optional)",
    "documents.decline.confirm": "Ablehnung bestätigen",
    "documents.decline.busy": "Wird abgelehnt…",
    "documents.decline.cancel": "Abbrechen",
    "documents.decline.failed": "Ablehnen war nicht möglich. Versuchen Sie es erneut.",
    "documents.decline.tooLong": "Begrenzen Sie den Grund auf {{max}} Zeichen.",
    "documents.decline.trackReason": "Grund: {{reason}}",
    "documents.decline.trackNoReason": "Grund: —"
  },
  "tr": {
    "documents.decline.button": "Reddet",
    "documents.decline.title": "Bu belge reddedilsin mi?",
    "documents.decline.body": "Gönderen reddettiğinizi görecek. Bu işlem geri alınamaz.",
    "documents.decline.reasonLabel": "Neden (isteğe bağlı)",
    "documents.decline.confirm": "Reddi onayla",
    "documents.decline.busy": "Reddediliyor…",
    "documents.decline.cancel": "Vazgeç",
    "documents.decline.failed": "Reddedilemedi. Tekrar deneyin.",
    "documents.decline.tooLong": "Nedeni en fazla {{max}} karakterle sınırlayın.",
    "documents.decline.trackReason": "Neden: {{reason}}",
    "documents.decline.trackNoReason": "Neden: —"
  }
}

for (const [lng, bundle] of Object.entries(DECLINE_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
