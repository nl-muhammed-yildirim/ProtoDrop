/**
 * T-031-01-02: document-view strings, kept out of the eager i18n bundle (TA-8.4 landing budget). DocumentPages imports this
 * module, and SignerPage is lazy, so the strings load with the signer route only.
 */
import i18n from '../../core/i18n/init'

export const DOCUMENT_VIEW_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.docView.label": "Document pages",
    "documents.docView.loading": "Loading the pages…",
    "documents.docView.page": "Page {{n}} of {{total}}",
    "documents.docView.failed": "We couldn't load the document.",
    "documents.docView.retry": "Try again"
  },
  "nl": {
    "documents.docView.label": "Documentpagina's",
    "documents.docView.loading": "Pagina's worden geladen…",
    "documents.docView.page": "Pagina {{n}} van {{total}}",
    "documents.docView.failed": "We konden het document niet laden.",
    "documents.docView.retry": "Opnieuw proberen"
  },
  "de": {
    "documents.docView.label": "Dokumentseiten",
    "documents.docView.loading": "Seiten werden geladen…",
    "documents.docView.page": "Seite {{n}} von {{total}}",
    "documents.docView.failed": "Das Dokument konnte nicht geladen werden.",
    "documents.docView.retry": "Erneut versuchen"
  },
  "fr": {
    "documents.docView.label": "Pages du document",
    "documents.docView.loading": "Chargement des pages…",
    "documents.docView.page": "Page {{n}} sur {{total}}",
    "documents.docView.failed": "Impossible de charger le document.",
    "documents.docView.retry": "Réessayer"
  },
  "es": {
    "documents.docView.label": "Páginas del documento",
    "documents.docView.loading": "Cargando las páginas…",
    "documents.docView.page": "Página {{n}} de {{total}}",
    "documents.docView.failed": "No pudimos cargar el documento.",
    "documents.docView.retry": "Reintentar"
  },
  "it": {
    "documents.docView.label": "Pagine del documento",
    "documents.docView.loading": "Caricamento delle pagine…",
    "documents.docView.page": "Pagina {{n}} di {{total}}",
    "documents.docView.failed": "Non è stato possibile caricare il documento.",
    "documents.docView.retry": "Riprova"
  },
  "pt": {
    "documents.docView.label": "Páginas do documento",
    "documents.docView.loading": "Carregando as páginas…",
    "documents.docView.page": "Página {{n}} de {{total}}",
    "documents.docView.failed": "Não foi possível carregar o documento.",
    "documents.docView.retry": "Tentar novamente"
  },
  "tr": {
    "documents.docView.label": "Belge sayfaları",
    "documents.docView.loading": "Sayfalar yükleniyor…",
    "documents.docView.page": "Sayfa {{n}} / {{total}}",
    "documents.docView.failed": "Belge yüklenemedi.",
    "documents.docView.retry": "Tekrar dene"
  }
}

for (const [lng, bundle] of Object.entries(DOCUMENT_VIEW_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
