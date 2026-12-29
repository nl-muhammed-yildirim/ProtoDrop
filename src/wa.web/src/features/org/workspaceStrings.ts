import i18n from '../../core/i18n/init'

/**
 * T-040-04-02 (US-040-04): the "sending as" line, the personal-send toggle and the organization plan block.
 * Kept out of the eager locale JSONs (bundle budget, TA-8.4); registered into i18n when this module loads.
 */
export const WORKSPACE_STRINGS: Record<string, Record<string, string>> = {
  en: {
    "org.sending.from": "Sending from {{name}}",
    "org.sending.personal": "Personal send instead",
    "org.sending.work": "Send from {{name}} instead",
    "org.plan.personal": "Your personal plan",
    "org.plan.organization": "Your organization plan (applies to work transfers)",
    "org.plan.workspace": "Work transfers sent from {{name}} use this plan.",
    "org.plan.maxTransfer": "Largest transfer: {{size}}",
    "org.plan.storage": "Storage: {{size}}",
    "org.plan.active": "Active transfers: {{value}}",
    "org.plan.retention": "Files kept for {{days}} days",
    "org.files.allWorkspaces": "All workspaces",
    "org.files.filterLabel": "Filter by workspace",
    "org.files.archived": "Workspace archived"
  },
  nl: {
    "org.sending.from": "Verzenden vanuit {{name}}",
    "org.sending.personal": "Liever persoonlijk verzenden",
    "org.sending.work": "Liever verzenden vanuit {{name}}",
    "org.plan.personal": "Uw persoonlijke abonnement",
    "org.plan.organization": "Uw organisatieabonnement (geldt voor werkoverdrachten)",
    "org.plan.workspace": "Werkoverdrachten vanuit {{name}} gebruiken dit abonnement.",
    "org.plan.maxTransfer": "Grootste overdracht: {{size}}",
    "org.plan.storage": "Opslag: {{size}}",
    "org.plan.active": "Actieve overdrachten: {{value}}",
    "org.plan.retention": "Bestanden blijven {{days}} dagen bewaard",
    "org.files.allWorkspaces": "Alle werkruimtes",
    "org.files.filterLabel": "Filter op werkruimte",
    "org.files.archived": "Werkruimte gearchiveerd"
  },
  de: {
    "org.sending.from": "Senden aus {{name}}",
    "org.sending.personal": "Stattdessen privat senden",
    "org.sending.work": "Stattdessen aus {{name}} senden",
    "org.plan.personal": "Ihr persönlicher Tarif",
    "org.plan.organization": "Ihr Organisationstarif (gilt für Arbeitsübertragungen)",
    "org.plan.workspace": "Übertragungen aus {{name}} nutzen diesen Tarif.",
    "org.plan.maxTransfer": "Größte Übertragung: {{size}}",
    "org.plan.storage": "Speicher: {{size}}",
    "org.plan.active": "Aktive Übertragungen: {{value}}",
    "org.plan.retention": "Dateien werden {{days}} Tage aufbewahrt",
    "org.files.allWorkspaces": "Alle Arbeitsbereiche",
    "org.files.filterLabel": "Nach Arbeitsbereich filtern",
    "org.files.archived": "Arbeitsbereich archiviert"
  },
  fr: {
    "org.sending.from": "Envoi depuis {{name}}",
    "org.sending.personal": "Envoyer en personnel à la place",
    "org.sending.work": "Envoyer depuis {{name}} à la place",
    "org.plan.personal": "Votre offre personnelle",
    "org.plan.organization": "Votre offre d'organisation (valable pour les transferts professionnels)",
    "org.plan.workspace": "Les transferts envoyés depuis {{name}} utilisent cette offre.",
    "org.plan.maxTransfer": "Plus gros transfert : {{size}}",
    "org.plan.storage": "Stockage : {{size}}",
    "org.plan.active": "Transferts actifs : {{value}}",
    "org.plan.retention": "Fichiers conservés {{days}} jours",
    "org.files.allWorkspaces": "Tous les espaces de travail",
    "org.files.filterLabel": "Filtrer par espace de travail",
    "org.files.archived": "Espace de travail archivé"
  },
  es: {
    "org.sending.from": "Enviando desde {{name}}",
    "org.sending.personal": "Enviar como personal",
    "org.sending.work": "Enviar desde {{name}}",
    "org.plan.personal": "Tu plan personal",
    "org.plan.organization": "El plan de tu organización (se aplica a las transferencias de trabajo)",
    "org.plan.workspace": "Las transferencias enviadas desde {{name}} usan este plan.",
    "org.plan.maxTransfer": "Transferencia máxima: {{size}}",
    "org.plan.storage": "Almacenamiento: {{size}}",
    "org.plan.active": "Transferencias activas: {{value}}",
    "org.plan.retention": "Archivos conservados {{days}} días",
    "org.files.allWorkspaces": "Todos los espacios de trabajo",
    "org.files.filterLabel": "Filtrar por espacio de trabajo",
    "org.files.archived": "Espacio de trabajo archivado"
  },
  it: {
    "org.sending.from": "Invio da {{name}}",
    "org.sending.personal": "Invia come personale",
    "org.sending.work": "Invia da {{name}}",
    "org.plan.personal": "Il tuo piano personale",
    "org.plan.organization": "Il piano della tua organizzazione (vale per i trasferimenti di lavoro)",
    "org.plan.workspace": "I trasferimenti inviati da {{name}} usano questo piano.",
    "org.plan.maxTransfer": "Trasferimento massimo: {{size}}",
    "org.plan.storage": "Spazio: {{size}}",
    "org.plan.active": "Trasferimenti attivi: {{value}}",
    "org.plan.retention": "File conservati per {{days}} giorni",
    "org.files.allWorkspaces": "Tutti gli spazi di lavoro",
    "org.files.filterLabel": "Filtra per spazio di lavoro",
    "org.files.archived": "Spazio di lavoro archiviato"
  },
  pt: {
    "org.sending.from": "A enviar de {{name}}",
    "org.sending.personal": "Enviar como pessoal",
    "org.sending.work": "Enviar de {{name}}",
    "org.plan.personal": "O seu plano pessoal",
    "org.plan.organization": "O plano da sua organização (aplica-se às transferências de trabalho)",
    "org.plan.workspace": "As transferências enviadas de {{name}} usam este plano.",
    "org.plan.maxTransfer": "Maior transferência: {{size}}",
    "org.plan.storage": "Armazenamento: {{size}}",
    "org.plan.active": "Transferências ativas: {{value}}",
    "org.plan.retention": "Ficheiros guardados durante {{days}} dias",
    "org.files.allWorkspaces": "Todos os espaços de trabalho",
    "org.files.filterLabel": "Filtrar por espaço de trabalho",
    "org.files.archived": "Espaço de trabalho arquivado"
  },
  tr: {
    "org.sending.from": "{{name}} adına gönderiliyor",
    "org.sending.personal": "Bunun yerine kişisel gönder",
    "org.sending.work": "Bunun yerine {{name}} adına gönder",
    "org.plan.personal": "Kişisel planınız",
    "org.plan.organization": "Kuruluş planınız (iş aktarımlarında geçerlidir)",
    "org.plan.workspace": "{{name}} adına gönderilen aktarımlar bu planı kullanır.",
    "org.plan.maxTransfer": "En büyük aktarım: {{size}}",
    "org.plan.storage": "Depolama: {{size}}",
    "org.plan.active": "Etkin aktarımlar: {{value}}",
    "org.plan.retention": "Dosyalar {{days}} gün saklanır",
    "org.files.allWorkspaces": "Tüm çalışma alanları",
    "org.files.filterLabel": "Çalışma alanına göre filtrele",
    "org.files.archived": "Çalışma alanı arşivlendi"
  }
}

for (const [lng, bundle] of Object.entries(WORKSPACE_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
