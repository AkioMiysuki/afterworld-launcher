# AFTERWORLD Launcher

Launcher portable pour serveur Garry's Mod. Il installe et met à jour les addons du serveur, puis lance le jeu directement connecté au serveur.

**[⬇ Télécharger le launcher](../../releases/latest/download/Launcher.exe)**

## Fonctionnalités

- **Aucune installation** : un seul fichier `Launcher.exe`, à lancer depuis n'importe quel dossier.
- **Collection Workshop** : abonnement et téléchargement des addons de la collection du serveur, y compris les addons non répertoriés, avec la progression affichée.
- **Jouer en un clic** : vérifie la collection, puis lance Garry's Mod connecté au serveur.
- **État du serveur** : en ligne ou hors ligne, avec le nombre de joueurs, rafraîchi toutes les 30 secondes.
- **Discord Rich Presence** : installe le module qui affiche le serveur sur le profil Discord du joueur. Désactivable dans les paramètres.
- **Aide Medal** : si Medal est ouvert, indique comment afficher le serveur sur Discord à la place de l'activité Medal. Rien n'est modifié dans Medal.
- **Mise à jour automatique** : au démarrage, le launcher installe la dernière release de ce dépôt.
- **Liens** : boutons vers le serveur Discord et la boutique.

## Pour les joueurs

1. Téléchargez `Launcher.exe` depuis la [dernière release](../../releases/latest).
2. Ouvrez-le. Si Windows affiche « Windows a protégé votre ordinateur », cliquez sur **Informations complémentaires**, puis sur **Exécuter quand même**. Le launcher n'est pas signé numériquement.
3. Cliquez sur **Jouer**.

**Configuration requise :** Windows 10 ou 11, Steam installé et Garry's Mod possédé. Le .NET Framework 4.x est déjà inclus dans Windows.

### Ce que le launcher modifie sur votre PC

| Élément | Emplacement |
|---|---|
| Abonnements aux addons de la collection | Votre compte Steam |
| Module Discord (`gmcl_drpc_win64.dll`, `gmcl_gdiscord_win32.dll`) | `GarrysMod/garrysmod/lua/bin/` |
| Paramètres du launcher | `%APPDATA%\AfterWorldLauncher\settings.txt` |

Les modules Discord sont des projets libres, [gmcl_drpc](https://github.com/shockpast/gmcl_drpc) et [gmod-discord-rpc](https://github.com/fluffy-servers/gmod-discord-rpc). Le launcher n'installe que des versions précises, vérifiées par leur empreinte SHA-256.

## Avertissement

Ce launcher n'est affilié ni à Valve, ni à Facepunch Studios, ni à Discord, ni à Medal.
