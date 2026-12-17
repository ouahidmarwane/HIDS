# 3esas

HIDS très léger pour Windows 10/11. 3esas observe le PC, compare à une référence et alerte. Il ne tue aucun processus, ne supprime aucun fichier et ne modifie aucun réglage.

## Installation

1. Copier le dossier `3esas` (celui qui contient `3esas.exe`, `installer_3esas.bat`, `installer.ps1`, `desinstaller.ps1`, ce fichier).
2. Clic droit sur `installer_3esas.bat` > **Exécuter en tant qu'administrateur**.
3. Vérifier les empreintes SHA-256 affichées, puis répondre `O`.

L'installateur copie 3esas dans `C:\Program Files\3esas` et crée la tâche planifiée **3esas** (ouverture de session, privilèges les plus élevés, fonctionne sur batterie). Les données vont dans `%LOCALAPPDATA%\3esas`.

Prérequis : .NET Framework 4.8 (déjà présent sur Windows 10 récent et Windows 11) et un compte administrateur (sinon le journal Sécurité et les tâches ne sont pas lus).

**Smart App Control** : le paquet distribué est signé (Authenticode, horodaté). Avant d'installer, clic droit sur `3esas.exe` > Propriétés > Signatures numériques pour voir le signataire. Un 3esas.exe non signé est bloqué sur les PC où Smart App Control est actif.

## Ce qui est surveillé

| Domaine | Détail |
| --- | --- |
| Persistance | Clés Run/RunOnce (HKLM, HKCU, Wow6432Node), Winlogon Shell/Userinit, IFEO Debugger, SilentProcessExit, AppInit_DLLs, dossiers Démarrage, tâches planifiées, services (ImagePath, ServiceDll, type de démarrage), abonnements WMI permanents |
| Journaux (temps réel) | 4720 compte créé, 4732/4728/4756 ajout à un groupe, 4625 échecs en rafale, 4698 tâche créée, 1102/104 journal effacé, 7045 service installé, Defender 5001/5010/5012/1116/1117/5007 |
| Fichiers | SHA-256 du fichier hosts, de `Program Files\Volt` s'il existe, et des chemins ajoutés dans Réglages |
| Réseau | Nouveaux ports en écoute TCP/UDP avec le programme propriétaire, DNS saisis à la main, proxy utilisateur et WinHTTP |
| Comptes et protections | Comptes locaux, membres du groupe Administrateurs, pare-feu par profil, antivirus du Centre de sécurité, exclusions Defender |
| Auto-protection | Tâche planifiée 3esas, fichiers installés, référence signée (HMAC) |

Le premier jour est un **apprentissage** : les changements entrent dans la référence sans alerte (sauf les événements Critique et l'auto-protection). La durée se règle dans Réglages.

## « C'est moi / normal »

Ouvrir 3esas (double-clic sur l'icône), choisir l'alerte, lire **Avant** / **Après**, puis :

- **C'est moi / normal** : la nouvelle valeur entre dans la référence, ce changement n'alertera plus. Pour un événement de journal, une règle est ajoutée.
- **Garder l'alerte** : l'alerte reste marquée, sans être répétée.

Une même alerte n'est émise qu'une fois par heure au plus. Icône verte : rien à lire ; orange : Attention non lue ; rouge : Critique non lue.

## Fichiers

- `%LOCALAPPDATA%\3esas\alertes.jsonl` : une alerte par ligne (`"type":"alerte"`), suivie des décisions (`"type":"decision"`)
- `reference.json` (signée), `reglages.json`, `etat.json`, `3esas.log` (fonctionnement et plantages)
- `3esas.exe --diagnostic` lit tout une fois et écrit `diagnostic.txt`, sans alerter

Limite connue : la clé HMAC est protégée par DPAPI au nom de l'utilisateur. Elle arrête une modification naïve de la référence, pas un programme malveillant qui tourne déjà sous ce compte.

## Désinstallation

Dans un terminal administrateur :

```
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\3esas\desinstaller.ps1"
```

Les données ne sont supprimées que si vous répondez `O`.

## Compiler

`build.bat` (csc.exe de .NET Framework 4.8) produit `bin\3esas.exe` et le dossier à partager `dist\3esas`. `build.bat signer` signe en plus `3esas.exe`, `installer.ps1` et `desinstaller.ps1` avec le certificat de signature de code du magasin Windows (variable `ESAS_CERT` pour choisir une empreinte précise). `tests\lancer_tests.bat` compile et lance les tests de la Logic.
