# Changelog

[Publier une version](CONTRIBUTING.md)

## Quotax, prochaine version

- Hors connexion : quand le réseau tombe, les derniers quotas restent affichés avec leur âge (« Relevé à 14:02 (il y a 12 min), hors connexion ») au lieu d'une erreur par compte, et les alertes ignorent ces relevés anciens. Quotax sonde le réseau toutes les 30 s et relit tous les quotas dès son retour.
- Sécurité des comptes : le cache de sessions est réservé à ton compte Windows, chiffré avec une entropie propre à Quotax, et un cache corrompu est mis de côté au lieu de bloquer le suivi. Les noms de profils sont plus stricts (80 caractères, noms réservés), une jonction ou un lien n'est jamais suivi, et un compte supprimé passe d'abord par un dossier de corbeille. Voir `SECURITY.md`.
- Nouveaux tests automatiques de l'îlot (`tests/test_island_ui.py`) : le vrai îlot tourne contre un faux moteur aux comptes fictifs, et les tests ouvrent et ferment des cartes, passent vite de l'une à l'autre (dont une carte fermée pendant qu'elle part), retirent une alerte, masquent et montrent l'îlot et changent de style. Ils utilisent une clé de registre à part : tes réglages ne sont pas touchés.
- Nouveau : **OpenCode** et sessions de **terminal**. OpenCode apparaît dans l'îlot (icône de son programme, sinon icône générique) avec ses sessions au travail ou inactives, lues en lecture seule dans sa base locale, et les jetons des sessions du jour dans l'infobulle ; il n'a pas de quota, Quotax affiche « pas de quota » et n'en invente aucun. Les sessions Claude Code lancées dans un terminal (ou un éditeur), jusque-là ignorées, sont comptées sous « Terminal » (en cours, en attente, inactives), sans double compte avec les fenêtres Claude. Les Codex CLI y sont comptés aussi, avec un état « inconnu » car il n'est pas lisible de façon fiable. Aucun contenu de conversation n'est lu.
- Nouveau : planifier un message (Réglages > Planifier). Choisis un compte Claude ou Codex, une conversation récente, un texte et une heure ou « au prochain reset du quota » ; Quotax reprend la conversation avec la commande officielle (`claude -p --resume`, `codex exec resume`), sans frappes simulées. Les tâches survivent à un redémarrage, le texte est effacé après l'envoi, une tâche en retard (veille) est marquée « manqué » au lieu d'être envoyée tard, un résultat incertain n'est jamais renvoyé, et une alerte donne le résultat. Chaque tâche peut être annulée.
- Nouvel assistant de premier lancement (3 pages, ignorable à tout moment) : il montre les applications trouvées (Claude, Codex, Antigravity, OpenCode) et leurs comptes, laisse choisir ce que l'îlot affiche et le lancement au démarrage de Windows, puis rappelle les gestes de l'îlot et les raccourcis. Il ne s'ouvre qu'une fois, jamais pour qui a déjà des réglages (mise à jour depuis Multi-Claude comprise), et se rouvre dans Réglages > Aide > Assistant de bienvenue.
- Accessibilité : nouveau raccourci global Ctrl+Alt+J pour mettre le focus clavier sur l'îlot (flèches entre les comptes, Entrée ouvre, Menu ou Maj+F10 ouvre le menu, Échap referme le détail). Le style Blanc a des contrastes corrigés (accents des applications, bordures), un test vérifie les contrastes WCAG AA de tous les styles. En contraste élevé de Windows, l'îlot et les menus reprennent les couleurs du système ; la taille du texte de Windows agrandit les polices des menus et des réglages (pas encore le texte de l'îlot). Les messages éphémères sont annoncés par le Narrateur.
- L'îlot s'ouvre de lui-même sur un événement important : quota sous 5 %, session qui attend ou connexion expirée. Le détail du compte apparaît 7 secondes avec le même rebond que le survol, puis se referme. Jamais pendant un survol, avec un détail déjà ouvert, au clavier ou en plein écran, sans prendre le focus ; au plus une fois par compte toutes les 4 minutes ; sans rebond si les animations sont réduites. Se coupe dans Réglages > Îlot.
- Nouveau **mode discret** (Réglages > Apparence, menu de l'îlot, menu de l'icône de la barre des tâches, raccourci Ctrl+Alt+D) : les noms de comptes, e-mails et libellés deviennent « Compte 1 », « Compte 2 »… sur l'îlot, les cartes, les infobulles, les menus, les réglages, les notifications et les toasts. Quotas et icônes restent visibles ; rien n'est perdu en le coupant. Option : s'active seul pendant le mode présentation de Windows. Ce n'est pas une protection contre les captures d'écran ni le partage d'écran.
- Nouvelle pastille de barre des tâches par compte (Réglages > Comptes, *Aucune* par défaut) : une pastille de couleur ou l'initiale du compte sur le bouton de sa fenêtre, pour distinguer deux profils Claude ou Codex sans ouvrir l'îlot. Posée par Windows sans toucher aux applications, retirée à la fermeture de Quotax.
- Multi-Claude s'appelle maintenant **Quotax**, avec une nouvelle icône : il ne suit plus seulement Claude, mais aussi Codex et Antigravity. L'exe devient `Quotax.exe` et le dépôt `Karmadibsa/quotax`. Au premier lancement, tes réglages, le lancement au démarrage de Windows et l'entrée du menu Démarrer sont repris ; un `MultiClaude.exe` reste à côté pour les anciens raccourcis et ouvre Quotax. Depuis la v3.5.0, installe cette version à la main une fois : l'ancienne ne reconnaît pas le nouveau nom du dépôt.
- Nouveau mode économie (Réglages > Apparence) : *Auto* (sur batterie ou en économie d'énergie Windows), *Toujours* ou *Jamais*. Actif, il espace les relevés (activité 6 s, fenêtres 45 s, quotas 15 min), remplace le verre flouté par la teinte seule et coupe les animations. Un texte dans les réglages dit quand il est actif.
- Nouveau « Diagnostic » dans Réglages > Aide : versions de Quotax, Windows, Python et des applications, applications installées ou ouvertes, nombre de comptes, dernier relevé et cause probable de chaque erreur, état du moteur, taille des données. « Exporter le rapport » affiche le texte avant de l'enregistrer ou de le copier ; noms de comptes (Compte 1, 2…), e-mails, dossier personnel et jetons y sont masqués. Rien n'est envoyé, et le signalement GitHub peut en joindre un résumé.
- Une icône dans la zone de notification : clic pour montrer ou masquer l'îlot, clic droit pour ouvrir un compte, Réglages, Actualiser ou Quitter. Son infobulle résume les comptes ouverts et le quota le plus bas ; elle disparaît proprement à la fermeture.
- Raccourcis clavier globaux, même quand une autre application a le focus : Ctrl+Alt+I affiche ou masque l'îlot, Ctrl+Alt+X l'agrandit ou le réduit, Ctrl+Alt+R actualise les quotas, Ctrl+Alt+P ouvre les réglages. Chacun se change ou se désactive dans Réglages > Îlot ; si une combinaison est déjà prise par une autre application, un message le dit et l'ancienne reste.
- Nouveau « Redémarrer » sur un compte ouvert (clic droit, ou Réglages > Comptes) : il ferme ce seul compte, attend la fin de ses processus puis le rouvre avec le même profil, Antigravity compris. Une session qui travaille ou attend demande confirmation.
- Après une mise à jour de Claude ou Codex, Quotax propose de rouvrir les comptes qui étaient ouverts, sans rien forcer. Une fermeture volontaire ne déclenche rien. Réglable dans Réglages > Comptes.
- Plusieurs écrans : Réglages > Îlot propose de poser l'îlot sur l'écran principal, celui du pointeur ou celui de la fenêtre active. Il reste centré et net quand la définition change d'un écran à l'autre, se replace quand un écran est branché, débranché ou change de résolution, et libère sa place réservée sur l'ancien écran.
- Le plein écran n'est regardé que sur l'écran de l'îlot, et une fenêtre simplement agrandie ne le masque jamais. Une liste de programmes (au clavier, ou « Ajouter le programme que je mets devant ») masque aussi l'îlot tant qu'ils sont devant ; il revient dès qu'on change de fenêtre, sans prendre le focus.
- Si le moteur des quotas se bloque sans s'arrêter, l'îlot le détecte (30 s sans signe de vie), le relance avec un délai croissant et le dit discrètement ; après 5 échecs de suite il abandonne avec un message clair et un choix « Relancer le moteur » dans le menu.
- Avant d'ouvrir un compte, l'îlot vérifie que l'application est là, que le dossier du compte existe et accepte l'écriture, et qu'il reste 500 Mo de disque. Sinon un message précis s'affiche, et aucun profil vide n'est créé.
- Quand le moteur des quotas s'arrête ou se bloque, les derniers quotas connus sont grisés avec « Relevé à HH:MM (moteur arrêté) » au lieu de ressembler à des valeurs en direct.
- Ouvrir un compte déjà utilisé par une autre fenêtre ou un autre processus est refusé avec un message clair, au lieu d'ouvrir une seconde fenêtre cassée.
- Un compte dont la fenêtre est fermée mais qui tourne encore caché près de l'horloge est fermé pour de bon après 1 min 30 sans session au travail, pour libérer la mémoire. Réglable dans Réglages > Comptes.
- Au survol d'un compte, sa carte s'agrandit et l'îlot descend sous elle seulement, en rebondissant : chaque quota avec sa jauge, sa remise à zéro et le rythme actuel. Elle remplace l'infobulle Windows et s'ouvre aussi au clavier.
- Une alerte entoure la carte de son compte d'une bordure de sa couleur jusqu'à ce qu'on l'ouvre ; son texte s'affiche dans le détail, avec une croix pour l'effacer (et « Tout effacer » s'il y en a plusieurs). Le message qui l'annonce a aussi une croix par ligne.
- Une alerte s'efface seule quand elle n'est plus vraie : quota remonté au-dessus du seuil ou remis à zéro, session qui ne t'attend plus, compte reconnecté, travail repris ou fenêtre du compte regardée.
- La carte ouverte prend la couleur de l'îlot ; d'une carte à l'autre, l'îlot glisse sous la nouvelle avec un léger rebond.
- Antigravity affiche aussi quand il travaille (couleur verte, alerte « a terminé »), comme Claude et Codex.
- L'îlot reste toujours centré en haut de l'écran : il ne se déplace plus en le glissant, et les boutons « Centrer » disparaissent.
- Jauges plus parlantes : vert, jaune sous 20 %, orange sous 10 %, rouge sous 5 %, rouge foncé sous 2 %.
- Nouvelle rubrique « Historique » : ce qui restait sur chaque quota, sur 24 heures ou 7 jours, avec export CSV. Gardé 30 jours sur ce PC.
- L'infobulle d'un compte annonce à quelle heure il serait vide au rythme actuel, ou qu'il tiendra jusqu'à la remise à zéro.
- Réglages > Aide > « Sauvegarder les réglages » : export des réglages (style, animations, îlot, noms des comptes, alertes, options) dans un fichier JSON, et restauration avec aperçu des changements et confirmation. Une copie des réglages actuels est gardée avant chaque restauration, avec un bouton pour l'annuler. Jamais de connexion, jeton, session, profil ni historique dans le fichier ; un fichier abîmé ou trop récent ne change rien.
- Chaque compte peut avoir une **description** (80 caractères, par exemple « client X, projet Y »), une **couleur** choisie dans une palette de 7 teintes lisibles aussi en daltonisme, et un **émoji ou une initiale** affiché à la place de l'icône dans l'îlot. Clic droit > « Description et couleur… », ou « Identité » dans Réglages > Comptes. La couleur borde la carte du compte, la description apparaît dans le détail au survol et dans les réglages. Rangé dans `labels.json` et inclus dans la sauvegarde des réglages ; renommer ou décrire un compte ne touche jamais à son profil, et rien n'est envoyé nulle part.

## Quotax v3.5.0 — Alertes, réglages et mises à jour

- Le ZIP contient son propre Python : il n'y a plus rien à installer avant de lancer Quotax.
- Chaque compte se colore selon son état : orange s'il a besoin de toi, vert s'il travaille, sans couleur s'il est arrêté. Cela se désactive dans les réglages.
- Une nouvelle version est annoncée dans l'îlot et s'installe d'un clic : téléchargement vérifié, ancienne version gardée, redémarrage automatique.
- Les fenêtres ouvertes sont lues directement dans Windows, sans lancer PowerShell toutes les 15 secondes : une ouverture ou une fermeture se voit en 2 secondes.
- Moins de processeur : seule la vue visible ondule, seul un compte qui a changé est redessiné, et tout s'arrête en plein écran ou session verrouillée.
- « Signaler un problème » ouvre une issue GitHub déjà remplie, à relire et à valider soi-même.
- Le menu, les réglages, les messages et les comptes partagent les mêmes animations : la sélection glisse, les contenus se fondent, et chaque geste peut être interrompu. Les réglages d'animation s'appliquent partout.
- Les réglages ont leur propre page, avec l'apparence, l'îlot, les alertes et les comptes. Le menu ne garde que les actions rapides.
- L'îlot prévient quand un quota baisse ou revient, quand une session attend une réponse, quand un travail se termine et quand une connexion expire. Tout se règle dans la rubrique « Alertes ».
- Un double-clic agrandit l'îlot et montre aussi les comptes fermés : un clic sur l'un d'eux l'ouvre. Un autre double-clic le replie.
- Le menu ouvre un compte fermé en un clic, sans passer par un sous-menu.
- L'îlot affiche le nombre de sessions en cours et en attente de chaque compte. Le réglage « Afficher le nombre de sessions » permet de l'enlever.
- L'îlot s'efface quand une fenêtre est en plein écran sur l'écran principal, puis revient. Le réglage « Masquer l'îlot en plein écran » permet de l'éviter.
- Reconnecter un compte Claude garde ses réglages et ses sessions locales : seule la connexion est remplacée. Un échec, une annulation ou une coupure remet le compte dans son état d'avant.
- La connexion gardée pour lire les quotas d'une fenêtre ouverte est oubliée dès que le compte change, ou que son profil est supprimé, renommé ou reconnecté.
- Un lien de dossier ou un nom court Windows ne peut plus désigner un autre compte, ni faire écrire une connexion Codex hors de son dossier.
- Les mises à jour proposées sont désormais celles de Quotax, plus celles d'AI Multi-Instance. La mise à jour ne touche jamais à `ClaudeProfiles/`, `CodexProfiles/` ni `data/`. Elle fonctionne aussi depuis le gestionnaire en console (`python\python.exe main.py`).
- La v3.0.0 suit encore AI Multi-Instance et n'annonce pas les versions de Quotax : installe la suivante à la main.
- Chaque version est testée et compilée automatiquement, et livrée avec son fichier `SHA256SUMS.txt`.

## Quotax v3.0.0 — L'îlot

- Un îlot toujours visible en haut de l'écran montre les quotas de 5 h et de 7 jours de chaque compte ouvert, et signale quand l'IA travaille.
- Antigravity rejoint Claude et Codex, avec des quotas séparés pour Gemini et Claude.
- Ouvrir, fermer, ajouter et renommer un compte se fait depuis l'îlot.
- Sept styles, dont du verre liquide, et des animations réglables.
- Un ZIP prêt à l'emploi, sans compilation.

## Unreleased

Changements repris d'AI Multi-Instance.

- Add a Windows setup script that finds or installs Git and Python, then puts AI Multi-Instance on the desktop with a shortcut.
- Attach the Windows installer to each GitHub release so the direct download stays current.
- Add Codex AFK for continuing a Desktop goal across signed-in accounts, with a quota budget and a stop control.
- Cycle compact, detailed, and hidden quota views in the menu. Show sign-in actions and allow refreshing one or all accounts.
- Verify goal resumption after switching Codex accounts and add a switch test with a clear result and activity log.
- Run automatic quota checks every five minutes while the manager has focus. Keep manual refresh available on demand.

## v2.1.0 — Shared history and live usage

<!-- source-only -->

- Add Shared history for Codex. Switch accounts in the main window while keeping local chats, or open separate windows in Isolated profiles. Confirm switches that close the current window.
- Add cancellable Codex browser sign-in and improve Claude sign-in recovery.
- Protect existing Claude data when more than one profile location is in use.
- Show remaining quotas in the menu and fetch current limits in Usage. Save the name or quota sort order across restarts.
- Improve desktop shortcuts, including a shortcut to the manager. Close instances in the background so the menu stays responsive.
- Check Git clones and GitHub ZIP downloads for changes to the program files. Offer fast-forward updates for clean clones of the official repository.
- Move profile manager settings and caches into `data/` and migrate existing files on startup.

## v2.0.1 — 2026-10-30

- Integrate #6: use Codex's bundled CLI to avoid package-identity startup errors. Thanks @nchiari.
- Integrate #9: find Claude's relocated data by its contents and restore backups to their original location. Thanks @gsuthrld01042026-commits.
- Isolate Claude's relocation target per profile, following the workaround confirmed in #7. Thanks @aszczu and @fichmand.
- Rediscover app executables after updates instead of crashing with WinError 2 (#8).
- Track profile names containing spaces correctly, including the top-level process when closing an instance.
- Follow data relocation during sign-in; support a first sign-in with no existing main data; recover correctly after cancellation or a failed restore.
- Reject invalid Windows profile names, report deletion and shortcut failures, and show launch errors in both entry points.
- Key usage caches by profile directory, avoid stale logins for signed-out profiles, and keep a corrupt account file from breaking the whole usage view.
- Share data-location checks with the diagnostic; handle cookie database paths containing `#` and release diagnostic SQLite handles promptly.
- Add Windows CI for Python 3.9 and 3.14, including builds of both executables. Fix Python 3.9 shortcut-launcher annotations.

Cowork VM startup and concurrent VMs remain unverified (#5). The full browser sign-in has not been tested with a new account; snapshot data moves and recovery are tested using temporary profiles.
