/**
 * T-030-04: void strings, kept out of the eager i18n bundle (TA-8.4 landing budget). VoidDialog, SignerPage and
 * DocumentTrackingPage import this module, and those pages are lazy, so the strings load with them only.
 */
import i18n from '../../core/i18n/init'

export const VOID_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.void.button": "Void",
    "documents.void.title": "Void this document?",
    "documents.void.body": "Pending signers will be notified.",
    "documents.void.confirm": "Void document",
    "documents.void.busy": "Voiding…",
    "documents.void.cancel": "Cancel",
    "documents.void.failed": "Couldn't void — try again.",
    "documents.void.alreadyCompleted": "This document is already completed.",
    "documents.void.signerVoidedBy": "This document was voided by {{name}}."
  },
  "nl": {
    "documents.void.button": "Ongeldig maken",
    "documents.void.title": "Dit document ongeldig maken?",
    "documents.void.body": "Wachtende ondertekenaars worden op de hoogte gebracht.",
    "documents.void.confirm": "Document ongeldig maken",
    "documents.void.busy": "Bezig met ongeldig maken…",
    "documents.void.cancel": "Annuleren",
    "documents.void.failed": "Ongeldig maken is niet gelukt. Probeer het opnieuw.",
    "documents.void.alreadyCompleted": "Dit document is al voltooid.",
    "documents.void.signerVoidedBy": "Dit document is ongeldig gemaakt door {{name}}."
  },
  "fr": {
    "documents.void.button": "Annuler le document",
    "documents.void.title": "Annuler ce document ?",
    "documents.void.body": "Les signataires en attente seront informés.",
    "documents.void.confirm": "Annuler le document",
    "documents.void.busy": "Annulation…",
    "documents.void.cancel": "Retour",
    "documents.void.failed": "Annulation impossible. Réessayez.",
    "documents.void.alreadyCompleted": "Ce document est déjà terminé.",
    "documents.void.signerVoidedBy": "Ce document a été annulé par {{name}}."
  },
  "es": {
    "documents.void.button": "Anular",
    "documents.void.title": "¿Anular este documento?",
    "documents.void.body": "Se avisará a los firmantes pendientes.",
    "documents.void.confirm": "Anular documento",
    "documents.void.busy": "Anulando…",
    "documents.void.cancel": "Cancelar",
    "documents.void.failed": "No se pudo anular. Inténtalo de nuevo.",
    "documents.void.alreadyCompleted": "Este documento ya está completado.",
    "documents.void.signerVoidedBy": "{{name}} anuló este documento."
  },
  "pt": {
    "documents.void.button": "Anular",
    "documents.void.title": "Anular este documento?",
    "documents.void.body": "Os signatários pendentes serão avisados.",
    "documents.void.confirm": "Anular documento",
    "documents.void.busy": "A anular…",
    "documents.void.cancel": "Cancelar",
    "documents.void.failed": "Não foi possível anular. Tente novamente.",
    "documents.void.alreadyCompleted": "Este documento já está concluído.",
    "documents.void.signerVoidedBy": "Este documento foi anulado por {{name}}."
  },
  "it": {
    "documents.void.button": "Annulla il documento",
    "documents.void.title": "Annullare questo documento?",
    "documents.void.body": "I firmatari in attesa saranno avvisati.",
    "documents.void.confirm": "Annulla documento",
    "documents.void.busy": "Annullamento…",
    "documents.void.cancel": "Indietro",
    "documents.void.failed": "Impossibile annullare. Riprova.",
    "documents.void.alreadyCompleted": "Questo documento è già completato.",
    "documents.void.signerVoidedBy": "Questo documento è stato annullato da {{name}}."
  },
  "de": {
    "documents.void.button": "Ungültig machen",
    "documents.void.title": "Dieses Dokument ungültig machen?",
    "documents.void.body": "Ausstehende Unterzeichner werden benachrichtigt.",
    "documents.void.confirm": "Dokument ungültig machen",
    "documents.void.busy": "Wird ungültig gemacht…",
    "documents.void.cancel": "Abbrechen",
    "documents.void.failed": "Ungültig machen fehlgeschlagen. Versuche es erneut.",
    "documents.void.alreadyCompleted": "Dieses Dokument ist bereits abgeschlossen.",
    "documents.void.signerVoidedBy": "Dieses Dokument wurde von {{name}} ungültig gemacht."
  },
  "tr": {
    "documents.void.button": "Geçersiz kıl",
    "documents.void.title": "Bu belge geçersiz kılınsın mı?",
    "documents.void.body": "Bekleyen imzacılar bilgilendirilecek.",
    "documents.void.confirm": "Belgeyi geçersiz kıl",
    "documents.void.busy": "Geçersiz kılınıyor…",
    "documents.void.cancel": "Vazgeç",
    "documents.void.failed": "Geçersiz kılınamadı. Tekrar deneyin.",
    "documents.void.alreadyCompleted": "Bu belge zaten tamamlandı.",
    "documents.void.signerVoidedBy": "Bu belge {{name}} tarafından geçersiz kılındı."
  }
}

for (const [lng, bundle] of Object.entries(VOID_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
