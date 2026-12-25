/**
 * T-032-03 (US-032-03, FR-032-4): the plain-language audit statement, kept out of the eager i18n bundle (TA-8.4 landing budget).
 * Only AuditStatement imports this module; SignerPage and DocumentTrackingPage are lazy, so it loads with them only.
 * One canonical string, never paraphrased per screen. Changing it is a product change: add a changelog line.
 * It names no retention day count (DOCUMENT_RETENTION_DAYS is not in the Limits Registry yet, D-40).
 *
 * Changelog:
 * v1 2026-12-25 T-032-03: initial FR-032-4 statement.
 */
import i18n from '../../core/i18n/init'

export const AUDIT_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "documents.audit.gdpr": "We log each view and signature with a hashed IP and a timestamp. No raw IP is kept."
  },
  "nl": {
    "documents.audit.gdpr": "We leggen elke weergave en handtekening vast met een gehasht IP-adres en een tijdstempel. Er wordt geen onbewerkt IP-adres bewaard."
  },
  "fr": {
    "documents.audit.gdpr": "Nous enregistrons chaque consultation et chaque signature avec une adresse IP hachée et un horodatage. Aucune adresse IP brute n'est conservée."
  },
  "es": {
    "documents.audit.gdpr": "Registramos cada visualización y firma con una IP con hash y una marca de tiempo. No se guarda ninguna IP sin procesar."
  },
  "pt": {
    "documents.audit.gdpr": "Registamos cada visualização e assinatura com um IP com hash e uma marca temporal. Nenhum IP em bruto é guardado."
  },
  "it": {
    "documents.audit.gdpr": "Registriamo ogni visualizzazione e firma con un IP sottoposto a hash e una marca temporale. Nessun IP in chiaro viene conservato."
  },
  "de": {
    "documents.audit.gdpr": "Wir protokollieren jede Ansicht und Unterschrift mit einer gehashten IP-Adresse und einem Zeitstempel. Die vollständige IP-Adresse wird nie gespeichert."
  },
  "tr": {
    "documents.audit.gdpr": "Her görüntülemeyi ve imzayı hash'lenmiş bir IP ve bir zaman damgasıyla kaydederiz. Ham IP saklanmaz."
  }
}

for (const [lng, bundle] of Object.entries(AUDIT_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
