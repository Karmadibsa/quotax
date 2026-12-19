<p align="center"><img src="app/logo.png" alt="" width="96"></p>

<h1 align="center">Quotax</h1>

<p align="center"><sub>Anciennement Multi-Claude.</sub></p>

<p align="center">
  Les quotas de tous tes comptes Claude, Codex et Antigravity, toujours visibles en haut de l'écran.<br>
  <em>A small Windows island showing the live quotas of all your Claude, Codex and Antigravity accounts.</em>
</p>

<p align="center"><img src="docs/ilot.png" alt="L'îlot au repos, puis agrandi en noir, en blanc et en verre" width="900"></p>

<p align="center"><sub>Comptes et quotas fictifs.</sub></p>

> Basé sur [**AI Multi-Instance**](https://github.com/Zoltak-Dev/ai-multi-instance) de Zoltak-Dev, sous licence MIT.
> Le gestionnaire de comptes, la lecture des quotas Claude et Codex et le relais automatique de Codex viennent de ce projet.
> Quotax y ajoute l'îlot, ses menus et Antigravity.

## Ce que montre l'îlot

- **Au repos :** l'icône de chaque application ouverte et deux petites barres. Celle du haut est la limite de 5 h, celle du bas la limite de 7 jours.
- **Agrandi, depuis le menu :** les pourcentages restants et le délai avant chaque remise à zéro.
<p align="center"><img src="docs/repos.png" alt="L'îlot au repos, petit, puis agrandi avec les pourcentages et les délais" width="900"></p>

- **Vague animée :** l'IA travaille en ce moment (Claude Code et Codex).
- **Fond coloré :** orange quand le compte a besoin de toi, vert quand il travaille, sans couleur quand il est arrêté.
- **Jauges :** vertes, puis jaunes sous 20 %, orange sous 10 %, rouges sous 5 % et rouge foncé sous 2 %.
- **Au survol :** la carte du compte s'agrandit et l'îlot descend sous elle seulement, avec le détail de chaque quota.
- **Bordure d'alerte :** une alerte manquée (quota bas, session qui attend…) entoure la carte du compte de sa couleur jusqu'à ce que tu l'ouvres. Une croix l'efface ; elle disparaît aussi seule quand elle n'est plus vraie.
- **Antigravity :** Gemini et Claude sont affichés séparément, car leurs quotas sont indépendants.
- **OpenCode :** ses sessions (au travail ou inactives) sont lues en lecture seule dans `~/.local/share/opencode/opencode.db`, avec les jetons des sessions commencées aujourd'hui. OpenCode n'a pas de quota : Quotax écrit « pas de quota ». Une session « occupée » muette depuis plus de 10 min est considérée comme arrêtée ; si le schéma de la base change, l'activité est signalée illisible plutôt que devinée.
- **Terminal :** les sessions Claude Code lancées hors d'une fenêtre Claude (terminal, éditeur) et les Codex CLI sont comptées dans une carte « Terminal ». Le compte et le projet ne sont pas attribués ; l'état des Codex CLI reste « inconnu ». Aucun contenu n'est lu.
- **Redémarrer :** « Redémarrer » (clic droit sur un compte ouvert, ou Réglages > Comptes) ferme ce seul compte, attend la fin de ses processus, puis le rouvre avec le même profil, Antigravity compris. Si une session travaille ou attend une réponse, Quotax demande d'abord. Si le compte ne se ferme pas, rien n'est rouvert.
- **Après une mise à jour :** quand Claude ou Codex se met à jour, Windows ferme leurs fenêtres. Quotax le voit (dossier d'installation changé) et propose de rouvrir uniquement les comptes qui étaient ouverts, sans rien lancer sans ton accord. Une fermeture volontaire ou un plantage ne déclenche rien. Désactivable dans Réglages > Comptes. Limite : seuls les comptes ouverts pendant que Quotax tourne sont retrouvés.
- **Arrière-plan :** un compte dont tu as fermé la fenêtre mais qui tourne encore caché près de l'horloge est fermé pour de bon après 1 min 30 sans session au travail. Désactivable dans Réglages > Comptes.

## Installation

Il faut Windows 10 ou 11 (64 bits) et au moins une des applications Claude, Codex ou Antigravity. Python est fourni dans le ZIP (environ 14 Mo), il n'y a rien d'autre à installer. Seule la v3.0.0 demande encore [Python](https://www.python.org/downloads/windows/) 3.9 ou plus récent.

1. Télécharge **`Multi-Claude-vX.Y.Z.zip`** depuis la [dernière version](https://github.com/Karmadibsa/quotax/releases/latest).
2. Décompresse-le où tu veux, sauf dans `Program Files` : l'application écrit dans son dossier.
3. Lance `Quotax.exe`. Garde-le avec les autres fichiers, il en a besoin.

L'exe n'est pas signé : au premier lancement, Windows peut afficher « Windows a protégé votre ordinateur ». Clique sur **Informations complémentaires**, puis **Exécuter quand même**. Tu peux aussi le compiler toi-même, voir [Développement](#développement).

Depuis la v3.0.0, quitte Quotax et décompresse la nouvelle version par-dessus l'ancienne. Ne supprime pas l'ancien dossier : il peut contenir les connexions de tes comptes. Ensuite, les mises à jour se font [depuis l'îlot](#mises-à-jour).

Pour revenir à la version précédente, voir [Revenir en arrière](CONTRIBUTING.md#revenir-en-arrière).

## Utilisation

| Geste | Effet |
| --- | --- |
| Clic sur un compte | Passe à sa fenêtre, l'îlot reste compact |
| Double-clic sur l'îlot | Grand affichage : délais et comptes fermés, avec un bouton « Ouvrir ». Un autre double-clic le replie |
| Clic droit sur l'îlot | Menu : actualiser, agrandir, ouvrir un compte fermé, réglages |
| Clic droit sur un compte | En plus : redémarrer, fermer, renommer, lui donner une description, une couleur et un émoji, se reconnecter, choisir quand il apparaît dans l'îlot |
| Bouton rond à droite, îlot agrandi | Le même menu |

<p align="center"><img src="docs/menus.png" alt="La page de réglages : le choix du style et des animations, puis la liste des comptes" width="820"></p>

Une icône dans la zone de notification (près de l'horloge) montre ou masque l'îlot d'un clic ; son menu (clic droit) ouvre un compte, les Réglages, actualise les quotas ou quitte.

La page **Réglages** a six rubriques : *Apparence*, *Îlot*, *Alertes*, *Comptes*, *Historique* et *Aide*. Elle permet aussi d'agrandir l'îlot au clic, au survol ou toujours, de lui réserver une place en haut de l'écran, de le lancer au démarrage de Windows, et d'ajouter un compte. Chaque réglage s'applique tout de suite.
La page **Réglages** a six rubriques : *Apparence*, *Îlot*, *Alertes*, *Comptes*, *Historique* et *Aide*. Elle permet aussi d'agrandir l'îlot au clic, au survol ou toujours, de lui réserver une place en haut de l'écran, de le lancer au démarrage de Windows, et d'ajouter un compte. Chaque réglage s'applique tout de suite. Dans *Îlot*, des raccourcis clavier globaux (par défaut Ctrl+Alt+I afficher/masquer, Ctrl+Alt+X agrandir/réduire, Ctrl+Alt+R actualiser, Ctrl+Alt+P réglages, Ctrl+Alt+J aller sur l'îlot au clavier : flèches entre les comptes, Entrée ouvre, Maj+F10 ou touche Menu ouvre le menu, Échap referme) se changent ou se désactivent un par un ; une combinaison déjà prise par une autre application est signalée et refusée. Sur un clavier AZERTY, Ctrl+Alt équivaut à AltGr : évite les combinaisons qui tapent un caractère (Ctrl+Alt+E donne €).
La page **Réglages** a six rubriques : *Apparence*, *Îlot*, *Alertes*, *Comptes*, *Historique* et *Aide*. Elle permet aussi d'agrandir l'îlot au clic, au survol ou toujours, de lui réserver une place en haut de l'écran, de le lancer au démarrage de Windows, et d'ajouter un compte. Chaque réglage s'applique tout de suite. Dans *Îlot*, des raccourcis clavier globaux (par défaut Ctrl+Alt+I afficher/masquer, Ctrl+Alt+X agrandir/réduire, Ctrl+Alt+R actualiser, Ctrl+Alt+P réglages, Ctrl+Alt+D mode discret) se changent ou se désactivent un par un ; une combinaison déjà prise par une autre application est signalée et refusée. Le **mode discret** (Réglages > Apparence, menu de l'îlot ou de l'icône, raccourci) remplace les noms de comptes par « Compte 1 », « Compte 2 »… partout, notifications comprises ; quotas et icônes restent visibles, et il peut s'activer seul pendant le mode présentation de Windows. Il masque l'affichage de Quotax uniquement : ce n'est pas une protection contre une capture d'écran ni un partage d'écran, et les autres applications montrent toujours les vrais noms. Sur un clavier AZERTY, Ctrl+Alt équivaut à AltGr : évite les combinaisons qui tapent un caractère (Ctrl+Alt+E donne €).
La page **Réglages** a six rubriques : *Apparence*, *Îlot*, *Alertes*, *Comptes*, *Historique* et *Aide*. Elle permet aussi d'agrandir l'îlot au clic, au survol ou toujours, de choisir son écran, de lui réserver une place en haut de l'écran, de le masquer en plein écran ou devant certains programmes, de le lancer au démarrage de Windows, et d'ajouter un compte. Chaque réglage s'applique tout de suite.

### Premier lancement

Au tout premier lancement (aucun réglage enregistré, ni de Quotax ni de Multi-Claude), un assistant de trois pages s'ouvre : 1) ce que Quotax a trouvé (Claude, Codex, Antigravity, OpenCode, installés ou non, avec les comptes déjà créés, et une explication pour ceux qui manquent) ; 2) les comptes à afficher dans l'îlot et le lancement au démarrage de Windows (désactivé par défaut) ; 3) les gestes de l'îlot (survol, clic, double-clic) et les raccourcis globaux. Chaque page a **Passer**, et Échap ferme l'assistant. Rien n'est ouvert, connecté ni modifié avant « Terminer ». Il ne revient plus une fois fini ou passé, et jamais pour qui met à jour depuis Multi-Claude. Pour le revoir : *Réglages > Aide > Assistant de bienvenue*. Limite : OpenCode est seulement détecté, il n'a pas encore de comptes dans l'îlot.

### Reconnecter un compte Claude

Seule la connexion du compte est remplacée. Ses réglages et ses sessions locales restent sur le PC, même si tu passes à un autre compte. Claude range les sessions par compte : celles de l'ancien peuvent donc ne plus s'afficher, mais leurs fichiers sont gardés. Les données web de l'ancien compte, comme ses brouillons, sont en revanche effacées. Les secrets enregistrés dans Claude, par exemple pour une extension, peuvent être à ressaisir.

### Alertes

Un message sous l'îlot te prévient quand :

- il reste 25, 10 ou 5 % d'un quota, ou qu'il est épuisé ;
- un quota épuisé ou presque est revenu ;
- une session Claude attend ta réponse ;
- un travail d'au moins 30 secondes est terminé ;
- la connexion d'un compte a expiré.

Sur un événement important (quota sous 5 %, session qui attend, connexion expirée), le détail du compte s'ouvre aussi tout seul 7 secondes puis se referme : jamais pendant un survol ou un plein écran, sans prendre le focus, au plus une fois par compte toutes les 4 minutes, sans rebond si les animations sont réduites. Se coupe dans **Réglages**, **Îlot**.

Un clic sur le message passe au compte ; sa croix efface l'alerte. Chaque alerte se coupe dans **Réglages**, **Alertes**, qui propose aussi les notifications Windows, une heure de silence et le silence la nuit. Pour un seul compte : clic droit dessus, **Alertes de ce compte**. En plein écran, les alertes attendent que tu en sortes ; pendant un silence, elles sont perdues.

Les quotas sont relevés toutes les 5 minutes : une alerte peut donc arriver avec ce retard. **Hors connexion**, Quotax garde les derniers quotas lus, en indique l'âge (« Relevé à 14:02 (il y a 12 min), hors connexion ») et relit tout dans les 30 s qui suivent le retour du réseau ; les alertes ignorent les relevés trop anciens. Limite : l'état « hors connexion » n'est écrit que sur les comptes dont le relevé est ancien ou absent, il n'y a pas encore de pastille dédiée dans l'îlot. Codex n'indique pas quand il attend une réponse, et Antigravity ne donne que ses quotas.

### Styles

Noir, blanc, ou verre : neutre, bleu, violet, rose ou vert.

<p align="center"><img src="docs/styles.png" alt="L'îlot en noir, blanc, verre neutre, bleu, violet, rose et vert" width="900"></p>

Le réglage **Effet de verre** va de *Léger* à *Liquide*. Plus il est poussé, plus les couleurs passent à travers et plus les bords courbent l'image. Le fond reste toujours fortement flouté pour que les chiffres se lisent. *Liquide* courbe fortement les bords, comme une goutte, mais se lit moins bien devant une page blanche.

<p align="center"><img src="docs/verre.png" alt="Les quatre niveaux de verre, de léger à liquide" width="900"></p>

Avec un style verre, l'îlot n'apparaît pas dans les captures ni les partages d'écran. Windows doit l'en exclure pour qu'il ne se reflète pas dans son propre verre.

### Animations

Le réglage **Animations** change leur style (*Aucune*, *Douces*, *Élastiques* ou *Gélatine*) et leur vitesse. Si les effets d'animation sont coupés dans Windows, l'îlot les coupe aussi.

### Pastille dans la barre des tâches

Dans **Réglages > Comptes**, chaque compte a un réglage *Pastille dans la barre des tâches* : *Aucune* (par défaut), *Couleur* ou *Initiale*. Quotax pose alors une petite pastille (couleur stable par compte, ou première lettre du nom) sur le bouton de chaque fenêtre ouverte de ce compte, avec l'API de Windows prévue pour cela. Seules les fenêtres des processus que Quotax attribue au compte sont touchées, rien n'est écrit dans l'application ni son installation, et les pastilles sont retirées dès que tu les coupes ou que tu quittes Quotax. Si Quotax est arrêté de force, une pastille reste jusqu'à la fermeture de la fenêtre. Une application qui pose elle-même une pastille (compteur de notifications) prend la place de celle de Quotax. Quotax ne change ni l'icône du bouton ni le regroupement : cela demanderait de modifier l'identité de la fenêtre d'une autre application, ce qui n'est pas fiable de l'extérieur (applications MSIX, boutons épinglés).

### Mode économie

Le réglage **Mode économie** a trois choix : *Auto* (par défaut), *Toujours* et *Jamais*. En *Auto*, il s'active sur batterie ou quand l'économie d'énergie de Windows est en route. Actif, Quotax relève l'activité toutes les 6 s au lieu de 2, scanne les fenêtres toutes les 45 s au lieu de 15, lit les quotas toutes les 15 min au lieu de 5, remplace le verre flouté par la teinte seule et coupe les animations. Les alertes restent actives ; l'heure du dernier relevé reste affichée. Le changement de source est détecté par Windows, l'économie d'énergie par une lecture par minute.

### Historique et temps restant

La rubrique **Historique** des réglages trace, pour chaque compte, ce qui restait sur chaque quota pendant les dernières 24 heures ou les 7 derniers jours. Une courbe s'arrête à chaque remise à zéro et à chaque période sans relevé (PC éteint, application fermée). Le survol, ou les flèches du clavier, donnent la valeur à chaque instant. L'historique s'exporte en CSV et s'efface d'un bouton. Il est gardé 30 jours dans `data/quota-history.jsonl`, sur ce PC seulement.

Quand un compte consomme régulièrement, la carte d'un compte, qui s'agrandit dans l'îlot au survol, et l'historique indiquent **à quelle heure il serait vide au rythme actuel**, ou qu'il tiendra jusqu'à la remise à zéro. Le rythme est mesuré sur les 2 dernières heures et les 45 dernières minutes : quand les deux diffèrent, l'historique donne une fourchette. Rien n'est affiché après une pause de 45 minutes, sans relevé récent, ou quand la baisse est trop faible pour être mesurée. C'est une estimation, pas une promesse : le service peut compter autrement.

### Planifier un message

Réglages > Planifier : choisis un compte Claude ou Codex, une conversation récente, écris le message et dis quand l'envoyer, à une heure (14:10) ou « au prochain reset du quota » (le reset de la limite 5 h, plus 30 secondes). Exemple : « quand mon quota de 5 h revient, envoie *continue* à cette conversation ».

Comment ça marche : Quotax lance la **ligne de commande officielle** (`claude -p --resume <conversation>` ou `codex exec resume <conversation> -`) avec le dossier d'état du compte. Le message passe par l'entrée standard, jamais par des frappes simulées dans une fenêtre, et aucune permission n'est accordée à ta place : si l'assistant demande une autorisation, la tâche ne la donne pas. Ces commandes doivent être installées et connectées sur ce PC. Pour un compte nommé, Quotax utilise le dossier `.claude` ou `.codex` de son profil s'il existe, sinon celui de ton dossier utilisateur ; une conversation absente de ce dossier est refusée dès la planification.

Règles de sûreté :
- Les tâches sont gardées dans `data/scheduled.json` et exécutées par le moteur : un redémarrage de Quotax ne les perd pas. Le texte du message est effacé du fichier dès l'envoi, et ne figure ni dans les alertes ni dans le diagnostic.
- Rien ne part pendant la veille ou si Quotax est fermé. Une tâche en retard de plus de 2 minutes est marquée **manqué** : elle reste dans la liste, elle n'est jamais envoyée en retard sans toi.
- Si le compte est en plein travail, la tâche attend ; passé les 2 minutes de tolérance, elle est manquée.
- Si Quotax s'arrête pendant l'envoi, ou si la commande ne répond pas en 15 minutes, le résultat est **inconnu** : vérifie la conversation, rien n'est renvoyé automatiquement.
- Une alerte donne le résultat : envoyé, non envoyé (connexion expirée, quota épuisé, conversation introuvable, réseau) ou manqué.
- Chaque tâche en attente a un bouton Annuler.

Limites : message unique (pas de répétition), Claude et Codex seulement. Antigravity et les applications de bureau n'offrent pas d'envoi à une conversation existante : rien n'est tenté pour eux.

### Sauvegarder les réglages

Réglages > Aide > « Sauvegarder les réglages » :

- **Exporter** écrit un fichier JSON versionné : style, verre, animations, vitesse, îlot, présence des comptes dans l'îlot, noms des comptes, réglages d'alerte et options.
- **Restaurer** lit un fichier, montre ce qui va changer et demande confirmation. Les valeurs inconnues ou invalides sont ignorées et comptées. Un fichier abîmé ou d'une version plus récente ne change rien. Les réglages absents du fichier restent tels quels (fusion).
- **Annuler la dernière restauration** : avant chaque restauration, tes réglages sont copiés dans `data/sauvegardes/` (les 5 dernières sont gardées).
- **Jamais sauvegardés :** connexions, jetons, cookies, sessions, profils, historique des quotas, alertes déjà signalées, pause des alertes, lancement au démarrage de Windows. Sur un autre PC, reconnecte tes comptes à la main.

### Mises à jour

L'îlot annonce une nouvelle version une fois, puis la garde en haut du menu. Rien ne s'installe sans ton clic. Le téléchargement est comparé à son empreinte SHA-256, l'ancienne version est gardée dans `previous-version`, tes comptes ne sont pas touchés et l'îlot redémarre seul. La vérification interroge GitHub au lancement puis toutes les 6 heures, sans rien envoyer sur toi.

Une copie clonée avec Git est prévenue aussi, mais se met à jour avec `git pull` puis `build.bat`.

### Diagnostic

*Réglages > Aide > Diagnostic* montre les versions (Quotax, Windows, Python, applications), ce qui est installé ou ouvert, le nombre de comptes, le dernier relevé et la cause probable des erreurs, l'état du moteur et la taille des fichiers de données. **Exporter le rapport** l'affiche d'abord, puis l'enregistre en JSON ou le copie. Les noms de comptes deviennent *Compte 1, 2…*, et les e-mails, le dossier personnel (`%USERPROFILE%`), les jetons, cookies et identifiants de session sont masqués. Rien n'est envoyé : le rapport ne quitte ce PC que si tu le joins toi-même. Limite : l'expurgation repose sur des motifs connus, relis l'aperçu avant de partager.

### Signaler un problème

Clic droit sur l'îlot, **Signaler un problème** : décris ce qui s'est passé, et la page GitHub s'ouvre déjà remplie. Rien n'est envoyé avant que tu valides sur GitHub. Les infos techniques jointes (version, Windows, style, nombre de comptes, dernière erreur) sont affichées avant, sans nom de compte, et tu peux les retirer. Le message est public et demande un compte GitHub.

### Fiabilité

Le moteur Python envoie un signe de vie toutes les 5 secondes. Sans nouvelle pendant 30 secondes, l'îlot le tue (avec ses sous-processus) et le relance, après 4 s, puis 8 s, 16 s… jusqu'à 60 s. Après 5 échecs de suite il s'arrête et propose **Relancer le moteur** dans le menu. Avant d'ouvrir un compte, l'îlot vérifie que l'application est installée, que le dossier du compte accepte l'écriture et qu'il reste 500 Mo libres. Limite : une action en cours (ouverture d'un compte) n'est jamais rejouée après un redémarrage.

### Gestionnaire complet

Le menu en console d'AI Multi-Instance reste disponible avec `python\python.exe main.py`, lancé depuis le dossier de Quotax, par exemple pour supprimer un compte ou utiliser le relais automatique de Codex. Son mode d'emploi est dans le [README d'origine](https://github.com/Zoltak-Dev/ai-multi-instance#readme).

## Tes données

Il n'y a ni serveur Quotax, ni statistiques d'utilisation.

- **Claude et Codex :** la session enregistrée sur ton PC sert à demander tes quotas à `claude.ai` et `chatgpt.com`, toutes les 5 minutes.
- **Copie de connexion :** Claude verrouille ses fichiers quand il est ouvert. Quotax garde donc une copie de la session dans `data/usage_cache.json`, chiffrée par Windows (DPAPI). Elle est illisible pour un autre utilisateur du PC, mais pas pour un programme lancé avec ton propre compte Windows. Le fichier n'est accessible qu'à ton compte. Détails et limites : [SECURITY.md](SECURITY.md).
- **Antigravity :** le quota est demandé à l'application elle-même, sur ton PC, avec le jeton local qu'elle dépose dans ton dossier utilisateur.
- **État « travaille » :** seuls les états des sessions sont relevés, pas le contenu des conversations.
- **Style verre :** la bande d'écran derrière l'îlot est lue pour être floutée. L'image reste en mémoire.
- **Mises à jour :** le gestionnaire en console consulte GitHub au démarrage, pour les versions de Quotax.

Les dossiers `ClaudeProfiles/`, `CodexProfiles/` et `data/` contiennent tes connexions. Ne les partage jamais. Git les ignore.

## Limites

- Les quotas viennent d'accès non documentés : une mise à jour d'une application peut casser leur lecture.
- L'îlot s'affiche sur un seul écran à la fois : l'écran principal, celui du pointeur ou celui de la fenêtre active (**Réglages**, **Îlot**). Il n'y a pas un îlot par écran. Il suit une fenêtre ou le pointeur avec un court délai, et pas pendant qu'un menu est ouvert.
- Le plein écran est reconnu à une fenêtre sans cadre qui couvre tout l'écran de l'îlot. Une fenêtre seulement agrandie ne le masque pas. Certains jeux en plein écran exclusif ou jouant sur un autre écran peuvent échapper à cette détection : ajoute alors leur programme à la liste.
- L'interface est en français.
- Vérifie que les conditions de chaque service t'autorisent à utiliser plusieurs comptes.

## Développement

| Fichier | Rôle |
| --- | --- |
| `app/` | L'interface (C#, WPF) : îlot, menus, styles |
| `backend.py` | Relie l'interface aux applications |
| `activity.py` | Activité des sessions et quotas d'Antigravity |
| `opencode.py` | Sessions OpenCode, lues en lecture seule dans sa base SQLite |
| `alerts.py` | Décide quand prévenir |
| `history.py` | Historique des quotas et estimation du temps restant |
| `diagnostic.py` | Diagnostic local et rapport expurgé (noms, e-mails, chemins, jetons) |
| `relaunch.py` | Retrouve les comptes à rouvrir après une mise à jour de Claude ou Codex |
| `backup.py` | Export et restauration des réglages |
| `scheduler.py` | Messages planifiés : tâches, règles de retard, lancement des commandes officielles |
| `engine.py`, `usage.py`, `main.py`, `afk.py` | AI Multi-Instance |

Pour compiler l'application, double-clique sur `build.bat` : il crée `Quotax.exe` avec le compilateur déjà présent dans Windows. Pour refaire le ZIP et lancer les tests, il faut Python 3.9 ou plus récent :

```powershell
python tools/package.py 3.5.0
python -m unittest discover
```

Le ZIP embarque le Python « embeddable » officiel, téléchargé depuis python.org, gardé dans `build/` et vérifié par son empreinte SHA-256. Avec `--sans-python`, le ZIP ne le contient pas.

Ces tests couvrent le gestionnaire, les mises à jour, le contenu du ZIP et la recherche de Python. Sous Windows, `tests/test_island_ui.py` compile l'îlot avec `csc.exe` et le pilote contre un faux moteur (`tests/fake_backend.py`, comptes fictifs, clé de registre à part, aucune capture) : une vingtaine de secondes, ignoré sans `csc.exe`. La publication d'une version et le retour arrière sont décrits dans [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

[MIT](LICENSE). Projet indépendant, sans lien avec Anthropic, OpenAI ou Google. Les noms et les icônes appartiennent à leurs propriétaires ; les icônes sont lues dans les applications installées, aucune n'est distribuée ici en fichier séparé.
