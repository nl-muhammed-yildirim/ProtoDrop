/**
 * T-031-01: sign-pad strings, kept out of the eager i18n bundle (TA-8.4 landing budget). SignaturePad imports this
 * module, and SignerPage is lazy, so the strings load with the signer route only.
 */
import i18n from '../../core/i18n/init'

export const SIGN_PAD_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.signPad.label": "Your signature",
    "documents.signPad.draw": "Draw",
    "documents.signPad.type": "Type",
    "documents.signPad.upload": "Upload",
    "documents.signPad.clear": "Clear",
    "documents.signPad.typeLabel": "Type your name",
    "documents.signPad.uploadLabel": "Choose an image (PNG, JPEG or WebP, up to 1 MB)",
    "documents.signPad.noCanvas": "Your browser can't draw here. Upload an image of your signature instead.",
    "documents.signPad.tooLarge": "This image is larger than 1 MB. Choose a smaller one.",
    "documents.signPad.wrongType": "Use a PNG, JPEG or WebP image.",
    "documents.signPad.sign": "Sign",
    "documents.signPad.signing": "Signing...",
    "documents.signPad.failed": "We couldn't save your signature. Try again."
  },
  "nl": {
    "documents.signPad.label": "Je handtekening",
    "documents.signPad.draw": "Tekenen",
    "documents.signPad.type": "Typen",
    "documents.signPad.upload": "Uploaden",
    "documents.signPad.clear": "Wissen",
    "documents.signPad.typeLabel": "Typ je naam",
    "documents.signPad.uploadLabel": "Kies een afbeelding (PNG, JPEG of WebP, tot 1 MB)",
    "documents.signPad.noCanvas": "Je browser kan hier niet tekenen. Upload in plaats daarvan een afbeelding van je handtekening.",
    "documents.signPad.tooLarge": "Deze afbeelding is groter dan 1 MB. Kies een kleinere.",
    "documents.signPad.wrongType": "Gebruik een PNG-, JPEG- of WebP-afbeelding.",
    "documents.signPad.sign": "Ondertekenen",
    "documents.signPad.signing": "Bezig met ondertekenen...",
    "documents.signPad.failed": "We konden je handtekening niet opslaan. Probeer het opnieuw."
  },
  "fr": {
    "documents.signPad.label": "Votre signature",
    "documents.signPad.draw": "Dessiner",
    "documents.signPad.type": "Saisir",
    "documents.signPad.upload": "Importer",
    "documents.signPad.clear": "Effacer",
    "documents.signPad.typeLabel": "Saisissez votre nom",
    "documents.signPad.uploadLabel": "Choisissez une image (PNG, JPEG ou WebP, jusqu'à 1 Mo)",
    "documents.signPad.noCanvas": "Votre navigateur ne peut pas dessiner ici. Importez plutôt une image de votre signature.",
    "documents.signPad.tooLarge": "Cette image dépasse 1 Mo. Choisissez-en une plus petite.",
    "documents.signPad.wrongType": "Utilisez une image PNG, JPEG ou WebP.",
    "documents.signPad.sign": "Signer",
    "documents.signPad.signing": "Signature en cours...",
    "documents.signPad.failed": "Nous n'avons pas pu enregistrer votre signature. Réessayez."
  },
  "es": {
    "documents.signPad.label": "Su firma",
    "documents.signPad.draw": "Dibujar",
    "documents.signPad.type": "Escribir",
    "documents.signPad.upload": "Subir",
    "documents.signPad.clear": "Borrar",
    "documents.signPad.typeLabel": "Escriba su nombre",
    "documents.signPad.uploadLabel": "Elija una imagen (PNG, JPEG o WebP, hasta 1 MB)",
    "documents.signPad.noCanvas": "Su navegador no puede dibujar aquí. Suba una imagen de su firma.",
    "documents.signPad.tooLarge": "Esta imagen supera 1 MB. Elija una más pequeña.",
    "documents.signPad.wrongType": "Use una imagen PNG, JPEG o WebP.",
    "documents.signPad.sign": "Firmar",
    "documents.signPad.signing": "Firmando...",
    "documents.signPad.failed": "No pudimos guardar su firma. Inténtelo de nuevo."
  },
  "pt": {
    "documents.signPad.label": "A sua assinatura",
    "documents.signPad.draw": "Desenhar",
    "documents.signPad.type": "Escrever",
    "documents.signPad.upload": "Carregar",
    "documents.signPad.clear": "Limpar",
    "documents.signPad.typeLabel": "Escreva o seu nome",
    "documents.signPad.uploadLabel": "Escolha uma imagem (PNG, JPEG ou WebP, até 1 MB)",
    "documents.signPad.noCanvas": "O seu navegador não consegue desenhar aqui. Carregue uma imagem da sua assinatura.",
    "documents.signPad.tooLarge": "Esta imagem tem mais de 1 MB. Escolha uma mais pequena.",
    "documents.signPad.wrongType": "Use uma imagem PNG, JPEG ou WebP.",
    "documents.signPad.sign": "Assinar",
    "documents.signPad.signing": "A assinar...",
    "documents.signPad.failed": "Não foi possível guardar a sua assinatura. Tente novamente."
  },
  "it": {
    "documents.signPad.label": "La tua firma",
    "documents.signPad.draw": "Disegna",
    "documents.signPad.type": "Scrivi",
    "documents.signPad.upload": "Carica",
    "documents.signPad.clear": "Cancella",
    "documents.signPad.typeLabel": "Scrivi il tuo nome",
    "documents.signPad.uploadLabel": "Scegli un'immagine (PNG, JPEG o WebP, fino a 1 MB)",
    "documents.signPad.noCanvas": "Il tuo browser non può disegnare qui. Carica invece un'immagine della tua firma.",
    "documents.signPad.tooLarge": "Questa immagine supera 1 MB. Scegline una più piccola.",
    "documents.signPad.wrongType": "Usa un'immagine PNG, JPEG o WebP.",
    "documents.signPad.sign": "Firma",
    "documents.signPad.signing": "Firma in corso...",
    "documents.signPad.failed": "Non siamo riusciti a salvare la tua firma. Riprova."
  },
  "de": {
    "documents.signPad.label": "Ihre Unterschrift",
    "documents.signPad.draw": "Zeichnen",
    "documents.signPad.type": "Tippen",
    "documents.signPad.upload": "Hochladen",
    "documents.signPad.clear": "Löschen",
    "documents.signPad.typeLabel": "Geben Sie Ihren Namen ein",
    "documents.signPad.uploadLabel": "Bild auswählen (PNG, JPEG oder WebP, bis 1 MB)",
    "documents.signPad.noCanvas": "Ihr Browser kann hier nicht zeichnen. Laden Sie stattdessen ein Bild Ihrer Unterschrift hoch.",
    "documents.signPad.tooLarge": "Dieses Bild ist größer als 1 MB. Wählen Sie ein kleineres.",
    "documents.signPad.wrongType": "Verwenden Sie ein PNG-, JPEG- oder WebP-Bild.",
    "documents.signPad.sign": "Unterschreiben",
    "documents.signPad.signing": "Wird unterschrieben...",
    "documents.signPad.failed": "Ihre Unterschrift konnte nicht gespeichert werden. Versuchen Sie es erneut."
  },
  "tr": {
    "documents.signPad.label": "İmzanız",
    "documents.signPad.draw": "Çiz",
    "documents.signPad.type": "Yaz",
    "documents.signPad.upload": "Yükle",
    "documents.signPad.clear": "Temizle",
    "documents.signPad.typeLabel": "Adınızı yazın",
    "documents.signPad.uploadLabel": "Bir görsel seçin (PNG, JPEG veya WebP, en fazla 1 MB)",
    "documents.signPad.noCanvas": "Tarayıcınız burada çizim yapamıyor. Bunun yerine imzanızın bir görselini yükleyin.",
    "documents.signPad.tooLarge": "Bu görsel 1 MB'tan büyük. Daha küçük bir görsel seçin.",
    "documents.signPad.wrongType": "PNG, JPEG veya WebP görseli kullanın.",
    "documents.signPad.sign": "İmzala",
    "documents.signPad.signing": "İmzalanıyor...",
    "documents.signPad.failed": "İmzanız kaydedilemedi. Tekrar deneyin."
  }
}

for (const [lng, bundle] of Object.entries(SIGN_PAD_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
