/**
 * T-030-01-02: "My documents" strings, kept out of the eager i18n bundle (TA-8.4 landing budget). MyDocumentsSection imports this
 * module and is itself lazy, so the strings load with the section only.
 */
import i18n from '../../core/i18n/init'

export const MY_DOCUMENTS_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.mine.loading": "Loading your documents…",
    "documents.mine.empty": "Documents you send for signature appear here.",
    "documents.mine.loadFailed": "We couldn't load your documents.",
    "documents.mine.retry": "Try again",
    "documents.mine.showMore": "Show more",
    "documents.mine.progress": "{{signed}} of {{total}} signed",
    "documents.mine.created": "Sent {{date}}"
  },
  "nl": {
    "documents.mine.loading": "Je documenten worden geladen…",
    "documents.mine.empty": "Documenten die je ter ondertekening verstuurt, verschijnen hier.",
    "documents.mine.loadFailed": "We konden je documenten niet laden.",
    "documents.mine.retry": "Opnieuw proberen",
    "documents.mine.showMore": "Meer tonen",
    "documents.mine.progress": "{{signed}} van {{total}} ondertekend",
    "documents.mine.created": "Verzonden op {{date}}"
  },
  "de": {
    "documents.mine.loading": "Dokumente werden geladen…",
    "documents.mine.empty": "Hier erscheinen Dokumente, die zur Unterschrift gesendet wurden.",
    "documents.mine.loadFailed": "Die Dokumente konnten nicht geladen werden.",
    "documents.mine.retry": "Erneut versuchen",
    "documents.mine.showMore": "Mehr anzeigen",
    "documents.mine.progress": "{{signed}} von {{total}} unterschrieben",
    "documents.mine.created": "Gesendet am {{date}}"
  },
  "fr": {
    "documents.mine.loading": "Chargement de vos documents…",
    "documents.mine.empty": "Les documents envoyés pour signature apparaissent ici.",
    "documents.mine.loadFailed": "Impossible de charger vos documents.",
    "documents.mine.retry": "Réessayer",
    "documents.mine.showMore": "Afficher plus",
    "documents.mine.progress": "{{signed}} sur {{total}} signés",
    "documents.mine.created": "Envoyé le {{date}}"
  },
  "es": {
    "documents.mine.loading": "Cargando tus documentos…",
    "documents.mine.empty": "Los documentos enviados para firmar aparecen aquí.",
    "documents.mine.loadFailed": "No pudimos cargar tus documentos.",
    "documents.mine.retry": "Reintentar",
    "documents.mine.showMore": "Mostrar más",
    "documents.mine.progress": "{{signed}} de {{total}} firmados",
    "documents.mine.created": "Enviado el {{date}}"
  },
  "it": {
    "documents.mine.loading": "Caricamento dei documenti…",
    "documents.mine.empty": "I documenti inviati per la firma appaiono qui.",
    "documents.mine.loadFailed": "Non è stato possibile caricare i documenti.",
    "documents.mine.retry": "Riprova",
    "documents.mine.showMore": "Mostra altri",
    "documents.mine.progress": "{{signed}} di {{total}} firmati",
    "documents.mine.created": "Inviato il {{date}}"
  },
  "pt": {
    "documents.mine.loading": "Carregando seus documentos…",
    "documents.mine.empty": "Os documentos enviados para assinatura aparecem aqui.",
    "documents.mine.loadFailed": "Não foi possível carregar seus documentos.",
    "documents.mine.retry": "Tentar novamente",
    "documents.mine.showMore": "Mostrar mais",
    "documents.mine.progress": "{{signed}} de {{total}} assinados",
    "documents.mine.created": "Enviado em {{date}}"
  },
  "tr": {
    "documents.mine.loading": "Belgeler yükleniyor…",
    "documents.mine.empty": "İmzaya gönderilen belgeler burada görünür.",
    "documents.mine.loadFailed": "Belgeler yüklenemedi.",
    "documents.mine.retry": "Tekrar dene",
    "documents.mine.showMore": "Daha fazla göster",
    "documents.mine.progress": "{{signed}}/{{total}} imzalandı",
    "documents.mine.created": "Gönderildi: {{date}}"
  }
}

for (const [lng, bundle] of Object.entries(MY_DOCUMENTS_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
