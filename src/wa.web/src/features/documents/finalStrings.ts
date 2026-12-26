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
    "documents.final.failed": "Could not get the final document. Try again.",
    "documents.final.partyHeading": "Your signed document",
    "documents.final.partyNote": "Everyone has signed. Each click makes a new download link.",
    "documents.final.methodDraw": "Drawn signature",
    "documents.final.methodType": "Typed signature",
    "documents.final.methodUpload": "Uploaded signature"
  },
  "nl": {
    "documents.final.download": "Definitieve versie downloaden",
    "documents.final.preparing": "Voorbereiden…",
    "documents.final.preparingNote": "Je definitieve document wordt voorbereid — we mailen het naar je.",
    "documents.final.expired": "Verlopen",
    "documents.final.expiredNote": "Het definitieve document is verlopen.",
    "documents.final.failed": "Het definitieve document kon niet worden opgehaald. Probeer het opnieuw.",
    "documents.final.partyHeading": "Je ondertekende document",
    "documents.final.partyNote": "Iedereen heeft getekend. Elke klik maakt een nieuwe downloadlink.",
    "documents.final.methodDraw": "Getekende handtekening",
    "documents.final.methodType": "Getypte handtekening",
    "documents.final.methodUpload": "Geüploade handtekening"
  },
  "fr": {
    "documents.final.download": "Télécharger le document final",
    "documents.final.preparing": "Préparation…",
    "documents.final.preparingNote": "Votre document final est en préparation — nous vous l'enverrons par e-mail.",
    "documents.final.expired": "Expiré",
    "documents.final.expiredNote": "Le document final a expiré.",
    "documents.final.failed": "Impossible d'obtenir le document final. Réessayez.",
    "documents.final.partyHeading": "Votre document signé",
    "documents.final.partyNote": "Tout le monde a signé. Chaque clic crée un nouveau lien de téléchargement.",
    "documents.final.methodDraw": "Signature dessinée",
    "documents.final.methodType": "Signature saisie",
    "documents.final.methodUpload": "Signature importée"
  },
  "de": {
    "documents.final.download": "Fertiges Dokument herunterladen",
    "documents.final.preparing": "Wird vorbereitet…",
    "documents.final.preparingNote": "Dein fertiges Dokument wird vorbereitet — wir senden es dir per E-Mail.",
    "documents.final.expired": "Abgelaufen",
    "documents.final.expiredNote": "Das fertige Dokument ist abgelaufen.",
    "documents.final.failed": "Das fertige Dokument konnte nicht abgerufen werden. Versuche es erneut.",
    "documents.final.partyHeading": "Ihr unterschriebenes Dokument",
    "documents.final.partyNote": "Alle haben unterschrieben. Jeder Klick erzeugt einen neuen Download-Link.",
    "documents.final.methodDraw": "Gezeichnete Unterschrift",
    "documents.final.methodType": "Getippte Unterschrift",
    "documents.final.methodUpload": "Hochgeladene Unterschrift"
  },
  "es": {
    "documents.final.download": "Descargar documento final",
    "documents.final.preparing": "Preparando…",
    "documents.final.preparingNote": "Tu documento final se está preparando — te lo enviaremos por correo.",
    "documents.final.expired": "Caducado",
    "documents.final.expiredNote": "El documento final ha caducado.",
    "documents.final.failed": "No se pudo obtener el documento final. Inténtalo de nuevo.",
    "documents.final.partyHeading": "Tu documento firmado",
    "documents.final.partyNote": "Todos han firmado. Cada clic crea un nuevo enlace de descarga.",
    "documents.final.methodDraw": "Firma dibujada",
    "documents.final.methodType": "Firma escrita",
    "documents.final.methodUpload": "Firma subida"
  },
  "it": {
    "documents.final.download": "Scarica il documento finale",
    "documents.final.preparing": "Preparazione…",
    "documents.final.preparingNote": "Il tuo documento finale è in preparazione — te lo invieremo via e-mail.",
    "documents.final.expired": "Scaduto",
    "documents.final.expiredNote": "Il documento finale è scaduto.",
    "documents.final.failed": "Impossibile ottenere il documento finale. Riprova.",
    "documents.final.partyHeading": "Il tuo documento firmato",
    "documents.final.partyNote": "Tutti hanno firmato. Ogni clic crea un nuovo link di download.",
    "documents.final.methodDraw": "Firma disegnata",
    "documents.final.methodType": "Firma digitata",
    "documents.final.methodUpload": "Firma caricata"
  },
  "pt": {
    "documents.final.download": "Transferir documento final",
    "documents.final.preparing": "A preparar…",
    "documents.final.preparingNote": "O seu documento final está a ser preparado — enviaremos por e-mail.",
    "documents.final.expired": "Expirado",
    "documents.final.expiredNote": "O documento final expirou.",
    "documents.final.failed": "Não foi possível obter o documento final. Tente novamente.",
    "documents.final.partyHeading": "O seu documento assinado",
    "documents.final.partyNote": "Todos assinaram. Cada clique cria um novo link de transferência.",
    "documents.final.methodDraw": "Assinatura desenhada",
    "documents.final.methodType": "Assinatura escrita",
    "documents.final.methodUpload": "Assinatura carregada"
  },
  "tr": {
    "documents.final.download": "Son belgeyi indir",
    "documents.final.preparing": "Hazırlanıyor…",
    "documents.final.preparingNote": "Son belgeniz hazırlanıyor — size e-posta ile göndereceğiz.",
    "documents.final.expired": "Süresi doldu",
    "documents.final.expiredNote": "Son belgenin süresi doldu.",
    "documents.final.failed": "Son belge alınamadı. Tekrar deneyin.",
    "documents.final.partyHeading": "İmzalanmış belgeniz",
    "documents.final.partyNote": "Herkes imzaladı. Her tıklama yeni bir indirme bağlantısı oluşturur.",
    "documents.final.methodDraw": "Çizilmiş imza",
    "documents.final.methodType": "Yazılmış imza",
    "documents.final.methodUpload": "Yüklenmiş imza"
  }
}

for (const [lng, bundle] of Object.entries(FINAL_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
