# 3esas

HIDS (système de détection d'intrusion sur l'hôte) très léger pour Windows 10/11. 3esas observe le PC, compare à une référence signée et alerte quand quelque chose change comme le ferait un logiciel malveillant : persistance, nouveaux comptes, services, fichiers système, ports ouverts, protections désactivées.

3esas ne corrige rien. Il ne tue aucun processus, ne supprime aucun fichier et ne modifie aucun réglage. Toutes les lectures se font en lecture seule (registre, journaux d'événements, fichiers).

## Utiliser

Téléchargez le paquet signé depuis les *Releases*, puis suivez [LISEZMOI.md](LISEZMOI.md) : installation, ce qui est surveillé, comment marquer un changement « C'est moi / normal ».

## Compiler

Aucune dépendance : C# 5 et .NET Framework 4.8, compilés avec le `csc.exe` présent dans Windows. Pas de NuGet.

```
build.bat            compile bin\3esas.exe et prépare dist\3esas
build.bat signer     idem, puis signe l'exe et les scripts (certificat de signature de code du magasin Windows)
tests\lancer_tests.bat
```

## Organisation

| Fichier | Rôle |
| --- | --- |
| `src/Logic.cs`, `src/LogicRegles.cs` | Logique sans dépendance Windows (entre `LOGIC-BEGIN` et `LOGIC-END`) : comparaison à la référence, gravité, déduplication, JSON/JSONL, HMAC |
| `src/CapteursPersistance.cs` | Registre (Run, Winlogon, IFEO, AppInit), dossiers Démarrage, tâches planifiées, services, WMI, auto-protection |
| `src/CapteursSysteme.cs` | Fichiers (SHA-256), ports en écoute, DNS et proxy, comptes, pare-feu et antivirus, journaux d'événements |
| `src/Moteur.cs` | Référence signée, planification, alertes, décisions, mode `--diagnostic` |
| `src/Interface.cs` | Icône de la barre des tâches et fenêtre WPF |
| `src/App.cs` | Point d'entrée, journal de fonctionnement, instance unique |
| `tests/EsasTests.cs` | Tests unitaires de la Logic (aussi compilables avec Mono : `mcs`) |
| `installer.ps1`, `desinstaller.ps1`, `signer.ps1` | Installation, désinstallation, signature |

## Licence

[MIT](LICENSE)
