import i18n from '../../core/i18n/init'
/**
 * T-040-01-04 (US-040-01): the Overview name-editor strings. Kept out of the eager locale JSONs (bundle budget, TA-8.4);
 * registered into i18n when this module loads (imported only by the lazy Overview page).
 */
export const OVERVIEW_STRINGS: Record<string, Record<string, string>> = {
  en: {
    "org.overview.edit": "Edit name",
    "org.overview.save": "Save",
    "org.overview.saving": "Saving…",
    "org.overview.cancel": "Cancel",
    "org.overview.saved": "Name saved.",
    "org.overview.failed": "The name could not be saved. Try again.",
    "org.overview.noAccess": "Only organization admins can change the name."
  },
  nl: {
    "org.overview.edit": "Naam wijzigen",
    "org.overview.save": "Opslaan",
    "org.overview.saving": "Opslaan…",
    "org.overview.cancel": "Annuleren",
    "org.overview.saved": "Naam opgeslagen.",
    "org.overview.failed": "De naam kon niet worden opgeslagen. Probeer het opnieuw.",
    "org.overview.noAccess": "Alleen organisatiebeheerders kunnen de naam wijzigen."
  },
  de: {
    "org.overview.edit": "Namen ändern",
    "org.overview.save": "Speichern",
    "org.overview.saving": "Wird gespeichert…",
    "org.overview.cancel": "Abbrechen",
    "org.overview.saved": "Name gespeichert.",
    "org.overview.failed": "Der Name konnte nicht gespeichert werden. Versuche es noch einmal.",
    "org.overview.noAccess": "Nur Organisationsadmins können den Namen ändern."
  },
  fr: {
    "org.overview.edit": "Modifier le nom",
    "org.overview.save": "Enregistrer",
    "org.overview.saving": "Enregistrement…",
    "org.overview.cancel": "Annuler",
    "org.overview.saved": "Nom enregistré.",
    "org.overview.failed": "Le nom n'a pas pu être enregistré. Réessayez.",
    "org.overview.noAccess": "Seuls les administrateurs de l'organisation peuvent modifier le nom."
  },
  es: {
    "org.overview.edit": "Cambiar el nombre",
    "org.overview.save": "Guardar",
    "org.overview.saving": "Guardando…",
    "org.overview.cancel": "Cancelar",
    "org.overview.saved": "Nombre guardado.",
    "org.overview.failed": "No se pudo guardar el nombre. Inténtalo de nuevo.",
    "org.overview.noAccess": "Solo los administradores de la organización pueden cambiar el nombre."
  },
  it: {
    "org.overview.edit": "Modifica nome",
    "org.overview.save": "Salva",
    "org.overview.saving": "Salvataggio…",
    "org.overview.cancel": "Annulla",
    "org.overview.saved": "Nome salvato.",
    "org.overview.failed": "Non è stato possibile salvare il nome. Riprova.",
    "org.overview.noAccess": "Solo gli amministratori dell'organizzazione possono cambiare il nome."
  },
  pt: {
    "org.overview.edit": "Alterar o nome",
    "org.overview.save": "Guardar",
    "org.overview.saving": "A guardar…",
    "org.overview.cancel": "Cancelar",
    "org.overview.saved": "Nome guardado.",
    "org.overview.failed": "Não foi possível guardar o nome. Tente novamente.",
    "org.overview.noAccess": "Só os administradores da organização podem alterar o nome."
  },
  tr: {
    "org.overview.edit": "Adı düzenle",
    "org.overview.save": "Kaydet",
    "org.overview.saving": "Kaydediliyor…",
    "org.overview.cancel": "İptal",
    "org.overview.saved": "Ad kaydedildi.",
    "org.overview.failed": "Ad kaydedilemedi. Tekrar deneyin.",
    "org.overview.noAccess": "Adı yalnızca kuruluş yöneticileri değiştirebilir."
  }
}

for (const [lng, bundle] of Object.entries(OVERVIEW_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
