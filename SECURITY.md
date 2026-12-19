# Sécurité

## Ce qui est protégé

- **Copie de session** (`data/usage_cache.json`) : chaque session est chiffrée avec DPAPI, portée **utilisateur Windows** (jamais machine), avec une entropie propre à Quotax. Aucun jeton n'est écrit en clair, ni dans les journaux, ni dans les messages d'erreur.
- **Droits du fichier** : à chaque écriture, les droits hérités sont retirés ; seuls ton compte Windows et SYSTEM y accèdent.
- **Écriture atomique** : fichier temporaire, `fsync`, puis remplacement. Une coupure ne laisse jamais un cache à moitié écrit.
- **Cache corrompu** : le fichier illisible est mis de côté en `usage_cache.corrupt` et un cache neuf repart. Un profil recréé, renommé ou reconnecté ne retrouve jamais une ancienne session (identité du fichier de cookies, de la clé et du compte).
- **Noms de profils** : refus de `..`, des séparateurs, de `:`, des caractères de contrôle, des noms réservés Windows (`CON`, `COM1`…), des noms finissant par un point ou un espace, et de plus de 80 caractères.
- **Jonctions et liens** : une opération sur un profil est refusée si le dossier est un lien, une jonction ou si son chemin réel sort du dossier des profils. Une jonction à l'intérieur d'un profil est retirée sans être suivie.
- **Suppression sûre** : le profil est d'abord déplacé dans `data/deleted-profiles/`, puis vidé. Ce qui reste verrouillé est effacé au prochain essai.

## Ce qui ne l'est pas

- DPAPI n'est **pas un bac à sable** : tout programme lancé avec ton compte Windows peut déchiffrer le cache (comme il peut lire les cookies des applications). L'entropie évite seulement un déchiffrement accidentel.
- Un administrateur de l'ordinateur peut changer les droits du fichier.
- Les dossiers `ClaudeProfiles/`, `CodexProfiles/` et `data/` contiennent tes connexions : ne les partage pas et ne les mets pas dans une sauvegarde publique.
- Le retrait des droits est « au mieux » : si `icacls` échoue, le fichier garde les droits du dossier `data/`.

## Signaler un problème

Ouvre une issue sans y mettre de jeton ni de cookie.
