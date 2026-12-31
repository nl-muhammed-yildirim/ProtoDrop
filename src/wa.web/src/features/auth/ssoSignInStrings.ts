/**
 * US-038-02 (F-ENT-001): strings of the "Sign in with your organization account" panel, kept out of the eager i18n bundle
 * (TA-8.4 landing budget). Only SsoSignInPanel imports this module, and AuthPage reaches that panel through a lazy chunk.
 * Keys follow auth.sso.* (3 segments).
 */
import i18n from '../../core/i18n/init'

export const SSO_SIGN_IN_STRINGS: Record<string, Record<string, string>> = {
  "en": {
    "auth.sso.button": "Sign in with your organization account",
    "auth.sso.busy": "Signing in…",
    "auth.sso.wait": "Signing in…",
    "auth.sso.linkRequired": "We found an account with this work email. To connect your work account, sign in below with your password or an email link, in this browser. If the email is not confirmed yet, use the email link.",
    "auth.sso.linkConflict": "This work email belongs to an account that is already connected to a different work identity. Ask your organization admin for help.",
    "auth.sso.notEntitled": "Your organization account cannot sign in here. Ask your organization admin to add you.",
    "auth.sso.badToken": "Microsoft did not accept this sign-in for this app. Try again, or ask your organization admin to check the connection.",
    "auth.sso.stateMismatch": "The sign-in took too long or was started twice. Start it again.",
    "auth.sso.upstream": "Microsoft could not be reached. Try again in a moment.",
    "auth.sso.unavailable": "Single sign-on is not available for this organization.",
    "auth.sso.retry": "Try again"
  },
  "nl": {
    "auth.sso.button": "Inloggen met je organisatieaccount",
    "auth.sso.busy": "Inloggen…",
    "auth.sso.wait": "Inloggen…",
    "auth.sso.linkRequired": "We hebben een account met dit werkmailadres gevonden. Log hieronder in met je wachtwoord of een e-maillink, in deze browser, om je werkaccount te koppelen. Is het e-mailadres nog niet bevestigd, gebruik dan de e-maillink.",
    "auth.sso.linkConflict": "Dit werkmailadres hoort bij een account dat al aan een andere werkidentiteit is gekoppeld. Vraag je organisatiebeheerder om hulp.",
    "auth.sso.notEntitled": "Je organisatieaccount kan hier niet inloggen. Vraag je organisatiebeheerder om je toe te voegen.",
    "auth.sso.badToken": "Microsoft heeft deze aanmelding voor deze app niet geaccepteerd. Probeer het opnieuw of vraag je organisatiebeheerder de koppeling te controleren.",
    "auth.sso.stateMismatch": "De aanmelding duurde te lang of is twee keer gestart. Begin opnieuw.",
    "auth.sso.upstream": "Microsoft is niet bereikbaar. Probeer het zo meteen opnieuw.",
    "auth.sso.unavailable": "Eenmalige aanmelding is niet beschikbaar voor deze organisatie.",
    "auth.sso.retry": "Probeer opnieuw"
  },
  "de": {
    "auth.sso.button": "Mit Ihrem Organisationskonto anmelden",
    "auth.sso.busy": "Anmeldung läuft…",
    "auth.sso.wait": "Anmeldung läuft…",
    "auth.sso.linkRequired": "Wir haben ein Konto mit dieser Arbeits-E-Mail gefunden. Um Ihr Arbeitskonto zu verbinden, melden Sie sich unten in diesem Browser mit Ihrem Passwort oder einem E-Mail-Link an. Ist die E-Mail noch nicht bestätigt, nutzen Sie den E-Mail-Link.",
    "auth.sso.linkConflict": "Diese Arbeits-E-Mail gehört zu einem Konto, das bereits mit einer anderen Arbeitsidentität verbunden ist. Bitten Sie Ihren Organisationsadmin um Hilfe.",
    "auth.sso.notEntitled": "Ihr Organisationskonto kann sich hier nicht anmelden. Bitten Sie Ihren Organisationsadmin, Sie hinzuzufügen.",
    "auth.sso.badToken": "Microsoft hat diese Anmeldung für diese App nicht akzeptiert. Versuchen Sie es erneut oder bitten Sie Ihren Organisationsadmin, die Verbindung zu prüfen.",
    "auth.sso.stateMismatch": "Die Anmeldung hat zu lange gedauert oder wurde zweimal gestartet. Starten Sie sie neu.",
    "auth.sso.upstream": "Microsoft ist nicht erreichbar. Versuchen Sie es gleich noch einmal.",
    "auth.sso.unavailable": "Single Sign-on ist für diese Organisation nicht verfügbar.",
    "auth.sso.retry": "Erneut versuchen"
  },
  "fr": {
    "auth.sso.button": "Se connecter avec votre compte d'organisation",
    "auth.sso.busy": "Connexion en cours…",
    "auth.sso.wait": "Connexion en cours…",
    "auth.sso.linkRequired": "Nous avons trouvé un compte avec cette adresse professionnelle. Pour relier votre compte professionnel, connectez-vous ci-dessous, dans ce navigateur, avec votre mot de passe ou un lien par e-mail. Si l'adresse n'est pas encore confirmée, utilisez le lien par e-mail.",
    "auth.sso.linkConflict": "Cette adresse professionnelle appartient à un compte déjà relié à une autre identité professionnelle. Demandez de l'aide à l'administrateur de votre organisation.",
    "auth.sso.notEntitled": "Votre compte d'organisation ne peut pas se connecter ici. Demandez à l'administrateur de votre organisation de vous ajouter.",
    "auth.sso.badToken": "Microsoft n'a pas accepté cette connexion pour cette application. Réessayez ou demandez à l'administrateur de vérifier la connexion.",
    "auth.sso.stateMismatch": "La connexion a pris trop de temps ou a été lancée deux fois. Recommencez.",
    "auth.sso.upstream": "Microsoft est injoignable. Réessayez dans un instant.",
    "auth.sso.unavailable": "L'authentification unique n'est pas disponible pour cette organisation.",
    "auth.sso.retry": "Réessayer"
  },
  "es": {
    "auth.sso.button": "Iniciar sesión con tu cuenta de organización",
    "auth.sso.busy": "Iniciando sesión…",
    "auth.sso.wait": "Iniciando sesión…",
    "auth.sso.linkRequired": "Encontramos una cuenta con este correo de trabajo. Para conectar tu cuenta de trabajo, inicia sesión abajo, en este navegador, con tu contraseña o un enlace por correo. Si el correo aún no está confirmado, usa el enlace por correo.",
    "auth.sso.linkConflict": "Este correo de trabajo pertenece a una cuenta que ya está conectada a otra identidad de trabajo. Pide ayuda al administrador de tu organización.",
    "auth.sso.notEntitled": "Tu cuenta de organización no puede iniciar sesión aquí. Pide al administrador de tu organización que te añada.",
    "auth.sso.badToken": "Microsoft no aceptó este inicio de sesión para esta aplicación. Inténtalo de nuevo o pide al administrador que revise la conexión.",
    "auth.sso.stateMismatch": "El inicio de sesión tardó demasiado o se inició dos veces. Empieza de nuevo.",
    "auth.sso.upstream": "No se pudo contactar con Microsoft. Inténtalo de nuevo en un momento.",
    "auth.sso.unavailable": "El inicio de sesión único no está disponible para esta organización.",
    "auth.sso.retry": "Intentar de nuevo"
  },
  "it": {
    "auth.sso.button": "Accedi con il tuo account dell'organizzazione",
    "auth.sso.busy": "Accesso in corso…",
    "auth.sso.wait": "Accesso in corso…",
    "auth.sso.linkRequired": "Abbiamo trovato un account con questa email di lavoro. Per collegare il tuo account di lavoro, accedi qui sotto, in questo browser, con la password o con un link via email. Se l'email non è ancora confermata, usa il link via email.",
    "auth.sso.linkConflict": "Questa email di lavoro appartiene a un account già collegato a un'altra identità di lavoro. Chiedi aiuto all'amministratore della tua organizzazione.",
    "auth.sso.notEntitled": "Il tuo account dell'organizzazione non può accedere qui. Chiedi all'amministratore della tua organizzazione di aggiungerti.",
    "auth.sso.badToken": "Microsoft non ha accettato questo accesso per questa app. Riprova o chiedi all'amministratore di verificare il collegamento.",
    "auth.sso.stateMismatch": "L'accesso ha richiesto troppo tempo o è stato avviato due volte. Ricomincia.",
    "auth.sso.upstream": "Impossibile raggiungere Microsoft. Riprova tra un momento.",
    "auth.sso.unavailable": "L'accesso singolo non è disponibile per questa organizzazione.",
    "auth.sso.retry": "Riprova"
  },
  "pt": {
    "auth.sso.button": "Entrar com a sua conta da organização",
    "auth.sso.busy": "A entrar…",
    "auth.sso.wait": "A entrar…",
    "auth.sso.linkRequired": "Encontrámos uma conta com este e-mail de trabalho. Para ligar a sua conta de trabalho, inicie sessão abaixo, neste navegador, com a palavra-passe ou um link por e-mail. Se o e-mail ainda não estiver confirmado, use o link por e-mail.",
    "auth.sso.linkConflict": "Este e-mail de trabalho pertence a uma conta já ligada a outra identidade de trabalho. Peça ajuda ao administrador da sua organização.",
    "auth.sso.notEntitled": "A sua conta da organização não pode entrar aqui. Peça ao administrador da sua organização que o adicione.",
    "auth.sso.badToken": "A Microsoft não aceitou este início de sessão para esta aplicação. Tente novamente ou peça ao administrador que verifique a ligação.",
    "auth.sso.stateMismatch": "O início de sessão demorou demasiado ou foi iniciado duas vezes. Comece de novo.",
    "auth.sso.upstream": "Não foi possível contactar a Microsoft. Tente novamente daqui a pouco.",
    "auth.sso.unavailable": "O início de sessão único não está disponível para esta organização.",
    "auth.sso.retry": "Tentar novamente"
  },
  "tr": {
    "auth.sso.button": "Kuruluş hesabınızla oturum açın",
    "auth.sso.busy": "Oturum açılıyor…",
    "auth.sso.wait": "Oturum açılıyor…",
    "auth.sso.linkRequired": "Bu iş e-postasıyla bir hesap bulduk. İş hesabınızı bağlamak için aşağıdan, bu tarayıcıda, parolanızla veya e-posta bağlantısıyla oturum açın. E-posta henüz doğrulanmadıysa e-posta bağlantısını kullanın.",
    "auth.sso.linkConflict": "Bu iş e-postası, zaten başka bir iş kimliğine bağlı bir hesaba ait. Kuruluş yöneticinizden yardım isteyin.",
    "auth.sso.notEntitled": "Kuruluş hesabınız burada oturum açamaz. Kuruluş yöneticinizden sizi eklemesini isteyin.",
    "auth.sso.badToken": "Microsoft bu oturum açmayı bu uygulama için kabul etmedi. Tekrar deneyin veya kuruluş yöneticinizden bağlantıyı kontrol etmesini isteyin.",
    "auth.sso.stateMismatch": "Oturum açma çok uzun sürdü veya iki kez başlatıldı. Yeniden başlatın.",
    "auth.sso.upstream": "Microsoft'a ulaşılamadı. Birazdan tekrar deneyin.",
    "auth.sso.unavailable": "Çoklu oturum açma bu kuruluş için kullanılamıyor.",
    "auth.sso.retry": "Tekrar dene"
  }
}

for (const [lng, bundle] of Object.entries(SSO_SIGN_IN_STRINGS)) i18n.addResourceBundle(lng, 'translation', bundle, true, false)
