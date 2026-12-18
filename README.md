# AFTERWORLD Launcher

Launcher portable pour serveur Garry's Mod. Il installe et met à jour les addons du serveur, puis lance le jeu directement connecté au serveur.

**[⬇ Télécharger le launcher](../../releases/latest/download/AfterWorld.Launcher.exe)**

## Fonctionnalités

- **Aucune installation** : un seul fichier `AfterWorld Launcher.exe`, à lancer depuis n'importe quel dossier.
- **Collection Workshop** : abonnement et téléchargement des addons de la collection du serveur, y compris les addons non répertoriés, avec la progression affichée.
- **Jouer en un clic** : vérifie la collection, puis lance Garry's Mod connecté au serveur.
- **État du serveur** : en ligne ou hors ligne, avec le nombre de joueurs, rafraîchi toutes les 30 secondes.
- **Discord Rich Presence** : installe le module qui affiche le serveur sur le profil Discord du joueur. Désactivable dans les paramètres.
- **Aide Medal** : si Medal est ouvert, indique comment afficher le serveur sur Discord à la place de l'activité Medal. Rien n'est modifié dans Medal.
- **Version x86-64 de Garry's Mod** : si GMod n'est pas sur la branche bêta `x86-64` (64 bits + Chromium, beaucoup moins de plantages), le launcher ferme Steam, choisit cette branche comme dans *Propriétés > Bêtas*, relance Steam et attend la fin du téléchargement. Réglable avec `GmodBranch` dans `launcher.ini` (vide = désactivé).
- **Détection de Steam** : Steam ouvert, registre Windows, liens `steam://`, puis dossiers habituels de chaque disque. En cas d'échec, le joueur choisit lui-même `steam.exe` (aussi dans *Paramètres > Emplacement de Steam*).
- **Mise à jour automatique** : au démarrage, le launcher installe la dernière release de ce dépôt.
- **Liens** : boutons vers le serveur Discord et la boutique.

## Pour les joueurs

1. Téléchargez `AfterWorld.Launcher.exe` depuis la [dernière release](../../releases/latest).
2. Ouvrez-le. Si Windows affiche « Windows a protégé votre ordinateur », cliquez sur **Informations complémentaires**, puis sur **Exécuter quand même**. Le launcher n'est pas signé numériquement.
3. Cliquez sur **Jouer**.

**Configuration requise :** Windows 10 ou 11, Steam installé et Garry's Mod possédé. Le .NET Framework 4.x est déjà inclus dans Windows.

### Ce que le launcher modifie sur votre PC

| Élément | Emplacement |
|---|---|
| Abonnements aux addons de la collection | Votre compte Steam |
| Module Discord (`gmcl_drpc_win64.dll`, `gmcl_gdiscord_win32.dll`) | `GarrysMod/garrysmod/lua/bin/` |
| Branche bêta de Garry's Mod (`BetaKey`, copie de l'original en `.bak`) | `steamapps/appmanifest_4000.acf` |
| Paramètres du launcher | `%APPDATA%\AfterWorldLauncher\settings.txt` |

Les modules Discord sont des projets libres, [gmcl_drpc](https://github.com/shockpast/gmcl_drpc) et [gmod-discord-rpc](https://github.com/fluffy-servers/gmod-discord-rpc). Le launcher n'installe que des versions précises, vérifiées par leur empreinte SHA-256.

## Pour l'administrateur

| Fichier | Rôle |
|---|---|
| `launcher.ini` | Configuration intégrée à l'EXE : nom, serveur, collection, liens, dépôt de mise à jour, branche GMod. |
| `build.bat` | Compile `AfterWorld Launcher.exe` avec le compilateur C# de Windows (aucun Visual Studio requis). |
| `webbuilder.bat` | Met à jour `site/` (version, date, taille et SHA-256 de `AfterWorld Launcher.exe`, IP, liens), puis crée `web/` et `web.zip` à envoyer sur l'hébergeur. |
| `publier.bat 1.0.3` | Change la version, lance `build.bat` et `webbuilder.bat`, commite, pousse, puis crée la release GitHub `v1.0.3` avec `AfterWorld.Launcher.exe` et sa copie `Launcher.exe`, que cherchent les launchers jusqu'à la 1.0.3. Nécessite [Git](https://git-scm.com) et [GitHub CLI](https://cli.github.com) (`gh auth login`). |
| `site/` | Site web. `cle-steam.php` (clé de l'API Steam) n'est jamais envoyé sur GitHub : copiez `cle-steam.exemple.php` en `cle-steam.php`, puis mettez-y la clé. |
| `tools/art.py`, `tools/bg.py` | Génèrent `src/background.jpg` et `src/launcher.ico` à partir des images de la maquette. |

## Avertissement

Ce launcher n'est affilié ni à Valve, ni à Facepunch Studios, ni à Discord, ni à Medal.
