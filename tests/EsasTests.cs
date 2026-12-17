// Tests unitaires de la Logic de 3esas. Aucune dependance a Windows.
using System;
using System.Collections.Generic;
using System.Text;

namespace Esas.Tests
{
    static class Programme
    {
        static int reussis, echoues;
        static bool courant;
        static string message;

        static void Verifier(bool condition, string quoi)
        {
            if (!condition && courant) { courant = false; message = quoi; }
        }

        static void Egal(object attendu, object obtenu, string quoi = "valeur")
        {
            Verifier(Equals(attendu, obtenu), quoi + " : attendu <" + attendu + ">, obtenu <" + obtenu + ">");
        }

        static void Test(string nom, Action corps)
        {
            courant = true;
            message = null;
            try { corps(); }
            catch (Exception ex) { courant = false; message = "exception " + ex.GetType().Name + " : " + ex.Message; }
            if (courant) reussis++;
            else { echoues++; Console.WriteLine("ECHEC  " + nom + " -> " + message); }
        }

        static readonly byte[] Cle = Encoding.UTF8.GetBytes("cle-de-test-3esas-0123456789abcd");
        static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.FromHours(1));

        static Ecart E(TypeEcart t, string cle, string avant, string apres) { return new Ecart(t, cle, avant, apres); }

        static EvenementJournal Evt(string journal, int id, params string[] donnees)
        {
            var e = new EvenementJournal();
            e.Journal = journal;
            e.Id = id;
            e.Date = T0;
            for (int i = 0; i + 1 < donnees.Length; i += 2) e.Donnees[donnees[i]] = donnees[i + 1];
            return e;
        }

        static int Main()
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            // ---------------- JSON
            Test("json : aller-retour d'un objet", () =>
            {
                string s = Json.Ecrire(new ObjetJson().Ajouter("a", "x").Ajouter("n", 42).Ajouter("b", true).Ajouter("z", null));
                Egal("{\"a\":\"x\",\"n\":42,\"b\":true,\"z\":null}", s, "texte");
                var d = (IDictionary<string, object>)Json.Lire(s);
                Egal("x", d["a"], "a"); Egal(42L, d["n"], "n"); Egal(true, d["b"], "b"); Verifier(d["z"] == null, "z null");
            });
            Test("json : échappements", () =>
            {
                string brut = "a\"b\\c\nd\te\u0001é";
                string s = Json.Ecrire(brut);
                Egal("\"a\\\"b\\\\c\\nd\\te\\u0001é\"", s, "écrit");
                Egal(brut, Json.Lire(s), "relu");
            });
            Test("json : \\u et barre oblique", () => Egal("é/", Json.Lire("\"\\u00e9\\/\"")));
            Test("json : tableaux imbriqués", () =>
            {
                var l = (List<object>)Json.Lire("[1, [2, 3], {\"k\": [ ]}, -4.5]");
                Egal(4, l.Count, "taille"); Egal(-4.5, l[3], "double");
                Egal(2, ((List<object>)l[1]).Count, "sous-tableau");
            });
            Test("json : rejette les caractères en trop", () =>
            {
                bool leve = false;
                try { Json.Lire("{} x"); } catch (FormatException) { leve = true; }
                Verifier(leve, "exception attendue");
            });
            Test("json : rejette un texte tronqué", () =>
            {
                bool leve = false;
                try { Json.Lire("{\"a\": \"b"); } catch (FormatException) { leve = true; }
                Verifier(leve, "exception attendue");
            });
            Test("json : accepte le BOM UTF-8", () => Egal(1L, Json.Lire("\uFEFF1")));
            Test("json : profondeur limitée", () =>
            {
                bool leve = false;
                try { Json.Lire(new string('[', 100) + new string(']', 100)); } catch (FormatException) { leve = true; }
                Verifier(leve, "exception attendue");
            });

            // ---------------- Champs
            Test("champs : composer et lire", () =>
            {
                string v = Champs.Composer("exec", "C:\\a.exe", "args", "-x;y=z");
                Egal("C:\\a.exe", Champs.Valeur(v, "exec"), "exec");
                Egal("-x;y=z", Champs.Valeur(v, "args"), "args avec ; et =");
                Egal("", Champs.Valeur(v, "absent"), "absent");
            });
            Test("champs : retours à la ligne neutralisés", () =>
                Egal("a b", Champs.Valeur(Champs.Composer("k", "a\nb"), "k")));

            // ---------------- Chemins
            Test("chemins : Temp est suspect", () => Verifier(Chemins.Suspect("C:\\Users\\x\\AppData\\Local\\Temp\\a.exe"), "temp"));
            Test("chemins : exe à la racine d'AppData est suspect", () =>
            {
                Verifier(Chemins.Suspect("\"C:\\Users\\x\\AppData\\Roaming\\upd.exe\" /s"), "racine roaming");
                Verifier(!Chemins.Suspect("C:\\Users\\x\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe /background"), "OneDrive normal");
            });
            Test("chemins : PowerShell encodé est suspect", () =>
            {
                Verifier(Chemins.Suspect("powershell.exe -NoP -enc SQBFAFgA"), "-enc");
                Verifier(Chemins.Suspect("powershell -w hidden -c iex(1)"), "hidden");
                Verifier(!Chemins.Suspect("powershell.exe -File C:\\Program Files\\X\\a.ps1"), "script normal");
            });
            Test("chemins : mshta, URL, certutil", () =>
            {
                Verifier(Chemins.Suspect("mshta vbscript:Execute(\"x\")"), "mshta");
                Verifier(Chemins.Suspect("rundll32 url.dll,FileProtocolHandler https://x.y"), "url");
                Verifier(Chemins.Suspect("certutil -urlcache -f a b"), "certutil");
            });
            Test("chemins : programme normal non suspect", () =>
                Verifier(!Chemins.Suspect("\"C:\\Program Files\\Volt\\Volt.exe\" --tray"), "Volt"));
            Test("chemins : extraire l'exécutable", () =>
            {
                Egal("C:\\Program Files\\A\\a.exe", Chemins.ExtraireExecutable("\"C:\\Program Files\\A\\a.exe\" -x"), "guillemets");
                Egal("C:\\Windows\\System32\\svchost.exe", Chemins.ExtraireExecutable("C:\\Windows\\System32\\svchost.exe -k netsvcs"), "sans guillemets");
                Egal("rundll32", Chemins.ExtraireExecutable("rundll32 a.dll,b"), "premier mot");
            });
            Test("chemins : normaliser les dossiers de version", () =>
            {
                Egal("c:\\users\\x\\appdata\\local\\discord\\*\\discord.exe",
                     Chemins.Normaliser("C:\\Users\\x\\AppData\\Local\\Discord\\app-1.0.9030\\Discord.exe"), "discord");
                Egal("c:\\edge\\*\\msedge.exe", Chemins.Normaliser("C:\\Edge\\120.0.2210.91\\msedge.exe"), "edge");
            });
            Test("chemins : emplacement système", () =>
            {
                Verifier(Chemins.EmplacementSysteme("%windir%\\system32\\a.exe"), "windir");
                Verifier(Chemins.EmplacementSysteme("C:\\Program Files (x86)\\x.exe"), "pf86");
                Verifier(!Chemins.EmplacementSysteme("C:\\Users\\x\\a.exe"), "users");
            });
            Test("chemins : boucle locale", () =>
            {
                Verifier(Chemins.EstBoucleLocale("127.0.0.1,::1"), "local");
                Verifier(!Chemins.EstBoucleLocale("0.0.0.0"), "toutes");
                Verifier(!Chemins.EstBoucleLocale(""), "vide");
            });

            // ---------------- Reseau
            Test("réseau : clés de port", () =>
            {
                Egal("tcp|c:\\a.exe|8080", Reseau.SousClePort("TCP", "C:\\A.exe", 8080), "fixe");
                Egal("tcp|c:\\a.exe|dyn", Reseau.SousClePort("tcp", "C:\\A.exe", 50000), "dynamique");
                Egal("udp|inconnu", Reseau.SousClePort("udp", "", 53), "udp");
            });
            Test("réseau : WinHTTP direct et proxy", () =>
            {
                byte[] direct = { 0x18, 0, 0, 0, 5, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                Egal("direct", Reseau.DecoderWinHttp(direct), "direct");
                var b = new List<byte> { 0x18, 0, 0, 0, 9, 0, 0, 0, 3, 0, 0, 0, 7, 0, 0, 0 };
                b.AddRange(Encoding.ASCII.GetBytes("p:3128"));
                b.Add((byte)'8');
                b.AddRange(new byte[] { 0, 0, 0, 0 });
                Egal("proxy=p:31288", Reseau.DecoderWinHttp(b.ToArray()), "proxy");
                Egal("inconnu", Reseau.DecoderWinHttp(new byte[] { 0x18, 0, 0, 0, 1, 0, 0, 0, 3, 0, 0, 0, 99, 0, 0, 0 }), "tronqué");
            });
            Test("réseau : état antivirus", () =>
            {
                bool actif, ajour;
                Reseau.DecoderEtatAntivirus(0x061100, out actif, out ajour); Verifier(actif && ajour, "actif à jour");
                Reseau.DecoderEtatAntivirus(0x060100, out actif, out ajour); Verifier(!actif, "inactif");
                Reseau.DecoderEtatAntivirus(0x061110, out actif, out ajour); Verifier(actif && !ajour, "pas à jour");
            });

            // ---------------- Comparateur
            Test("comparateur : ajout, modification, suppression", () =>
            {
                var r = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "reg|a", "1" }, { "reg|b", "2" }, { "svc|x", "9" } };
                var i = new Instantane("reg"); i.Ajouter("a", "1"); i.Ajouter("b", "3"); i.Ajouter("c", "4");
                var e = Comparateur.Comparer(r, i);
                Egal(2, e.Count, "nombre");
                Egal(TypeEcart.Modification, e[0].Type, "b modifié"); Egal("2", e[0].Avant, "avant");
                Egal(TypeEcart.Ajout, e[1].Type, "c ajouté");
            });
            Test("comparateur : suppression détectée", () =>
            {
                var r = new Dictionary<string, string> { { "tache|\\x", "v" } };
                var e = Comparateur.Comparer(r, new Instantane("tache"));
                Egal(1, e.Count, "nombre"); Egal(TypeEcart.Suppression, e[0].Type, "type");
            });
            Test("comparateur : instantané incomplet = pas de suppression", () =>
            {
                var r = new Dictionary<string, string> { { "tache|\\a\\x", "v" }, { "tache|\\b\\y", "v" } };
                var i = new Instantane("tache"); i.MarquerIncomplet("\\a\\");
                var e = Comparateur.Comparer(r, i);
                Egal(1, e.Count, "seule la zone lisible"); Egal("tache|\\b\\y", e[0].Cle, "clé");
                i.Complet = false;
                Egal(0, Comparateur.Comparer(r, i).Count, "rien si incomplet");
            });
            Test("comparateur : casse des clés ignorée", () =>
            {
                var r = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "reg|HKLM\\Run|A", "1" } };
                var i = new Instantane("reg"); i.Ajouter("hklm\\run|a", "1");
                Egal(0, Comparateur.Comparer(r, i).Count, "aucun écart");
            });

            // ---------------- Reference
            Test("référence : signature valide après aller-retour", () =>
            {
                var r = Reference.Nouvelle(T0, 24);
                r.Elements["reg|x|y"] = "C:\\a.exe \"é\"";
                r.AjouterRegle("evt|4625", T0);
                bool ok;
                var r2 = Reference.Charger(r.Serialiser(Cle), Cle, out ok);
                Verifier(ok, "signature");
                Egal("C:\\a.exe \"é\"", r2.Elements["reg|x|y"], "valeur");
                Verifier(r2.EstAutorise("evt|4625"), "règle");
                Egal(r.Canonique(), r2.Canonique(), "canonique stable");
            });
            Test("référence : modification détectée par le HMAC", () =>
            {
                var r = Reference.Nouvelle(T0, 24);
                r.Elements["reg|x|y"] = "1";
                string s = r.Serialiser(Cle).Replace("\"1\"", "\"2\"");
                bool ok;
                Reference.Charger(s, Cle, out ok);
                Verifier(!ok, "signature invalide attendue");
            });
            Test("référence : mauvaise clé refusée", () =>
            {
                bool ok;
                Reference.Charger(Reference.Nouvelle(T0, 1).Serialiser(Cle), Encoding.UTF8.GetBytes("autre"), out ok);
                Verifier(!ok, "refus");
            });
            Test("référence : mode apprentissage", () =>
            {
                var r = Reference.Nouvelle(T0, 24);
                Verifier(r.EnApprentissage(T0.AddHours(23)), "pendant");
                Verifier(!r.EnApprentissage(T0.AddHours(24)), "après");
            });
            Test("référence : appliquer un écart", () =>
            {
                var r = Reference.Nouvelle(T0, 0);
                r.Appliquer(E(TypeEcart.Ajout, "a|1", null, "v"));
                Egal("v", r.Elements["a|1"], "ajout");
                r.Appliquer(E(TypeEcart.Suppression, "a|1", "v", null));
                Verifier(!r.Elements.ContainsKey("a|1"), "suppression");
            });

            // ---------------- Gravite des ecarts
            Test("gravité : Run normal = Attention, suspect = Critique", () =>
            {
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "reg|HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run|X", null, "C:\\Program Files\\X\\x.exe")).Gravite, "normal");
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "reg|HKCU\\...\\Run|X", null, "C:\\Users\\a\\AppData\\Roaming\\x.exe")).Gravite, "suspect");
                Egal(Gravite.Info, ReglesGravite.Evaluer(E(TypeEcart.Suppression, "reg|HKCU\\...\\Run|X", "x", null)).Gravite, "retrait");
            });
            Test("gravité : Winlogon et IFEO = Critique", () =>
            {
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Modification, "reg|HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon|Shell", "explorer.exe", "explorer.exe, x.exe")).Gravite, "winlogon");
                var ev = ReglesGravite.Evaluer(E(TypeEcart.Ajout, "reg|HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Image File Execution Options\\sethc.exe|Debugger", null, "cmd.exe"));
                Egal(Gravite.Critique, ev.Gravite, "ifeo"); Verifier(ev.Titre.Contains("sethc.exe"), "nom du programme");
            });
            Test("gravité : AppInit_DLLs", () =>
            {
                string k = "reg|HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Windows|AppInit_DLLs";
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Modification, k, "", "C:\\x.dll")).Gravite, "dll");
                Egal(Gravite.Info, ReglesGravite.Evaluer(E(TypeEcart.Modification, k, "C:\\x.dll", "")).Gravite, "vidé");
            });
            Test("gravité : script dans Démarrage = Critique", () =>
            {
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "demarrage|utilisateur|a.vbs", null, "sha256=1")).Gravite, "vbs");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "demarrage|utilisateur|Volt.lnk", null, "sha256=1")).Gravite, "lnk");
            });
            Test("gravité : tâches Microsoft vs autres", () =>
            {
                string sys = Champs.Composer("actif", "1", "exec", "%windir%\\system32\\sc.exe");
                Egal(Gravite.Info, ReglesGravite.Evaluer(E(TypeEcart.Modification, "tache|\\Microsoft\\Windows\\X", "a", sys)).Gravite, "microsoft");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "tache|\\Updater", null, Champs.Composer("exec", "C:\\Program Files\\U\\u.exe"))).Gravite, "autre");
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "tache|\\Microsoft\\Fake", null, Champs.Composer("exec", "powershell", "args", "-enc AAA"))).Gravite, "déguisée");
                Verifier(ReglesGravite.Evaluer(E(TypeEcart.Suppression, "tache|\\Microsoft\\X", "a", null)).Silencieux, "suppression MS silencieuse");
            });
            Test("gravité : services", () =>
            {
                string av = Champs.Composer("type", "16", "start", "2", "image", "C:\\Windows\\a.exe");
                string sec = Champs.Composer("type", "16", "start", "4", "image", "C:\\Windows\\a.exe");
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Modification, "svc|WinDefend", av, sec)).Gravite, "désactivé");
                Egal(Gravite.Info, ReglesGravite.Evaluer(E(TypeEcart.Modification, "svc|MapsBroker", av, sec)).Gravite, "start ordinaire");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Modification, "svc|X", av, Champs.Composer("type", "16", "start", "2", "image", "C:\\Windows\\b.exe"))).Gravite, "image");
                Verifier(ReglesGravite.Evaluer(E(TypeEcart.Ajout, "svc|drv", null, Champs.Composer("type", "1", "start", "3", "image", "x.sys"))).Titre.StartsWith("Nouveau pilote"), "pilote");
            });
            Test("gravité : ports", () =>
            {
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "port|tcp|c:\\a.exe|4444", null, "0.0.0.0")).Gravite, "réseau");
                Egal(Gravite.Info, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "port|tcp|c:\\a.exe|4444", null, "127.0.0.1")).Gravite, "local");
                Verifier(ReglesGravite.Evaluer(E(TypeEcart.Suppression, "port|tcp|c:\\a.exe|4444", "0.0.0.0", null)).Silencieux, "fermeture silencieuse");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Modification, "port|tcp|c:\\a.exe|4444", "127.0.0.1", "0.0.0.0")).Gravite, "ouverture");
            });
            Test("gravité : comptes et administrateurs", () =>
            {
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "cpt|admin|S-1-5-21-1", null, "PC\\pirate")).Gravite, "admin");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "cpt|compte|pirate", null, "actif=1")).Gravite, "compte");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Modification, "cpt|compte|Invité", "actif=0", "actif=1")).Gravite, "réactivé");
            });
            Test("gravité : protections", () =>
            {
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Modification, "prot|parefeu|Public", "1", "0")).Gravite, "pare-feu");
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Modification, "prot|av|Bitdefender", "actif=1\najour=1", "actif=0\najour=1")).Gravite, "av off");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Modification, "prot|av|Bitdefender", "actif=1\najour=1", "actif=1\najour=0")).Gravite, "av vieux");
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "prot|exclusion|Paths|C:\\x", null, "0")).Gravite, "exclusion");
            });
            Test("gravité : auto-protection", () =>
            {
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Suppression, "soi|tache", "x", null)).Gravite, "tâche supprimée");
                Verifier(ReglesGravite.Evaluer(E(TypeEcart.Ajout, "soi|tache", null, "x")).Silencieux, "ajout silencieux");
            });
            Test("gravité : hosts, DNS, proxy, WMI", () =>
            {
                Verifier(ReglesGravite.Evaluer(E(TypeEcart.Modification, "fichier|C:\\Windows\\System32\\drivers\\etc\\hosts", "a", "b")).Titre.Contains("hosts"), "hosts");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Modification, "net|dns|{x}", "1.1.1.1", "6.6.6.6")).Gravite, "dns");
                Egal(Gravite.Attention, ReglesGravite.Evaluer(E(TypeEcart.Modification, "net|proxy|utilisateur", "actif=0", "actif=1\nserveur=p:80")).Gravite, "proxy");
                Egal(Gravite.Critique, ReglesGravite.Evaluer(E(TypeEcart.Ajout, "wmi|CommandLineEventConsumer|x", null, "cmd")).Gravite, "wmi");
            });
            Test("gravité : écart vers alerte", () =>
            {
                var e = E(TypeEcart.Ajout, "tache|\\T", null, Champs.Composer("exec", "\"C:\\a b\\t.exe\"", "args", ""));
                Alerte a = ReglesGravite.VersAlerte(e, ReglesGravite.Evaluer(e), "Tâches", T0);
                Egal("tache|\\T", a.Cle, "clé"); Egal("\\T", a.Objet, "objet");
                Egal("Programme : C:\\a b\\t.exe", a.Cause, "cause"); Verifier(a.EstEcart, "est un écart");
            });

            // ---------------- Evenements
            Test("événements : compte créé", () =>
            {
                Alerte a = ReglesEvenements.Evaluer(Evt("Security", 4720, "TargetUserName", "pirate", "SubjectUserName", "PC", "SubjectDomainName", "MAISON"), null);
                Egal(Gravite.Attention, a.Gravite, "gravité"); Egal("Par : MAISON\\PC", a.Cause, "cause"); Verifier(!a.EstEcart, "événement");
            });
            Test("événements : ajout aux Administrateurs = Critique", () =>
            {
                Alerte a = ReglesEvenements.Evaluer(Evt("Security", 4732, "TargetSid", "S-1-5-32-544", "TargetUserName", "Administrateurs", "MemberSid", "S-1-5-21-9", "MemberName", "-"), null);
                Egal(Gravite.Critique, a.Gravite, "gravité"); Egal("S-1-5-21-9", a.Apres, "membre par SID");
                Egal(Gravite.Info, ReglesEvenements.Evaluer(Evt("Security", 4732, "TargetSid", "S-1-5-32-555"), null).Gravite, "autre groupe");
            });
            Test("événements : rafale d'échecs 4625", () =>
            {
                var r = new CompteurRafale { Seuil = 3, Fenetre = TimeSpan.FromMinutes(5) };
                Verifier(ReglesEvenements.Evaluer(Evt("Security", 4625), r) == null, "1er");
                Verifier(ReglesEvenements.Evaluer(Evt("Security", 4625), r) == null, "2e");
                Alerte a = ReglesEvenements.Evaluer(Evt("Security", 4625, "IpAddress", "10.0.0.9"), r);
                Verifier(a != null && a.Titre.Contains("3 en 5 min"), "rafale"); Verifier(a.Cause.Contains("10.0.0.9"), "adresse");
            });
            Test("rafale : fenêtre glissante", () =>
            {
                var r = new CompteurRafale { Seuil = 3, Fenetre = TimeSpan.FromMinutes(5) };
                r.Enregistrer(T0); r.Enregistrer(T0.AddMinutes(1));
                Verifier(!r.Enregistrer(T0.AddMinutes(7)), "les anciens sont sortis");
                Verifier(!r.Enregistrer(T0.AddMinutes(8)), "seulement 2 dans la fenêtre");
                Verifier(r.Enregistrer(T0.AddMinutes(9)), "3 dans la fenêtre");
            });
            Test("événements : journal effacé, service, Defender", () =>
            {
                Egal(Gravite.Critique, ReglesEvenements.Evaluer(Evt("Security", 1102), null).Gravite, "1102");
                Egal(Gravite.Info, ReglesEvenements.Evaluer(Evt("System", 7045, "ServiceName", "s", "ImagePath", "C:\\Windows\\s.exe"), null).Gravite, "7045 normal");
                Egal(Gravite.Critique, ReglesEvenements.Evaluer(Evt("System", 7045, "ServiceName", "s", "ImagePath", "C:\\Windows\\Temp\\s.exe"), null).Gravite, "7045 temp");
                Egal(Gravite.Critique, ReglesEvenements.Evaluer(Evt(ReglesEvenements.JournalDefender, 5007, "New Value", "HKLM\\SOFTWARE\\Microsoft\\Windows Defender\\Exclusions\\Paths\\C:\\x = 0x0"), null).Gravite, "exclusion");
                Verifier(ReglesEvenements.Evaluer(Evt(ReglesEvenements.JournalDefender, 5007, "New Value", "HKLM\\...\\Scan\\X"), null) == null, "5007 ordinaire ignoré");
                Verifier(ReglesEvenements.Evaluer(Evt("Application", 1000), null) == null, "journal inconnu");
            });

            // ---------------- Deduplication et decisions
            Test("dédoublonnage : une fois par heure", () =>
            {
                var d = new Dedoublonneur();
                Verifier(d.Autoriser("k", T0), "1re");
                Verifier(!d.Autoriser("k", T0.AddMinutes(59)), "dans l'heure");
                Verifier(d.Autoriser("k", T0.AddMinutes(61)), "après une heure");
                Verifier(d.Autoriser("autre", T0), "autre clé");
            });
            Test("décisions : écart déjà signalé non répété", () =>
            {
                var d = new Dedoublonneur();
                var a1 = new Alerte { Cle = "reg|x", Apres = "v" };
                var a2 = new Alerte { Cle = "reg|x", Apres = "v" };
                var existantes = new List<Alerte> { a1 };
                a1.Statut = Statuts.Gardee;
                Verifier(!Decisions.DoitEmettre(a2, existantes, d, T0.AddHours(5)), "gardée");
                a1.Statut = Statuts.Autorisee;
                Verifier(Decisions.DoitEmettre(a2, existantes, d, T0.AddHours(5)), "autorisée puis revenue");
            });
            Test("décisions : C'est moi met à jour la référence", () =>
            {
                var r = Reference.Nouvelle(T0, 0);
                r.Elements["reg|x"] = "ancien";
                Decisions.Autoriser(r, new Alerte { Cle = "reg|x", Avant = "ancien", Apres = "nouveau" }, T0);
                Egal("nouveau", r.Elements["reg|x"], "modif");
                Decisions.Autoriser(r, new Alerte { Cle = "reg|x", Avant = "nouveau", Apres = null }, T0);
                Verifier(!r.Elements.ContainsKey("reg|x"), "suppression");
                Decisions.Autoriser(r, new Alerte { Cle = "evt|4625" }, T0);
                Verifier(r.EstAutorise("evt|4625"), "règle d'événement");
            });
            Test("décisions : pire alerte non lue", () =>
            {
                var l = new List<Alerte> { new Alerte { Gravite = Gravite.Info }, new Alerte { Gravite = Gravite.Critique }, new Alerte { Gravite = Gravite.Attention } };
                var lues = new HashSet<string>();
                Egal(Gravite.Critique, Decisions.PireNonLue(l, lues), "critique");
                lues.Add(l[1].Id);
                Egal(Gravite.Attention, Decisions.PireNonLue(l, lues), "critique lue");
                l[2].Statut = Statuts.Autorisee;
                Egal(Gravite.Info, Decisions.PireNonLue(l, lues), "attention autorisée");
                Verifier(Decisions.PireNonLue(new List<Alerte>(), lues) == null, "aucune");
            });

            // ---------------- JSONL, CSV, reglages, etat
            Test("jsonl : alertes et décisions fusionnées", () =>
            {
                var a = new Alerte { Date = T0, Gravite = Gravite.Critique, Titre = "T", Cle = "reg|x", Apres = "v" };
                var lignes = new List<string> { Jsonl.LigneAlerte(a), "pas du json", Jsonl.LigneDecision(a.Id, Statuts.Autorisee, T0), "" };
                int err;
                var l = Jsonl.Fusionner(lignes, out err);
                Egal(1, l.Count, "nombre"); Egal(1, err, "ligne invalide comptée");
                Egal(Statuts.Autorisee, l[0].Statut, "statut"); Egal(Gravite.Critique, l[0].Gravite, "gravité");
                Egal(T0, l[0].Date, "date"); Verifier(l[0].Avant == null, "avant null");
            });
            Test("jsonl : une ligne sans retour à la ligne", () =>
            {
                string s = Jsonl.LigneAlerte(new Alerte { Titre = "a\nb", Objet = "x\r\ny" });
                Verifier(s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0, "une seule ligne");
            });
            Test("csv : échappement et injection de formule", () =>
            {
                Egal("\"a;b\"", Csv.Champ("a;b"), "point-virgule");
                Egal("\"x\"\"y\"", Csv.Champ("x\"y"), "guillemet");
                Egal("'=SOMME(A1)", Csv.Champ("=SOMME(A1)"), "formule");
                Egal(10, Csv.Ligne(new Alerte()).Split(';').Length, "10 colonnes");
            });
            Test("réglages : valeurs par défaut et bornes", () =>
            {
                Reglages r = Reglages.Charger("{\"seuilEchecs\": 1000, \"intervalleMinutes\": 1, \"chemins\": [\"C:\\\\a\", \"C:\\\\a\", \"\"]}");
                Egal(100, r.SeuilEchecs, "seuil borné"); Egal(5, r.IntervalleMinutes, "intervalle borné");
                Egal(1, r.Chemins.Count, "chemins dédoublonnés"); Egal(24, r.ApprentissageHeures, "défaut");
                Egal(5, Reglages.Charger("corrompu").SeuilEchecs, "texte corrompu");
            });
            Test("réglages : aller-retour", () =>
            {
                var r = new Reglages { SeuilEchecs = 7, NotifierAttention = false };
                r.Chemins.Add("D:\\Données");
                Reglages r2 = Reglages.Charger(r.Serialiser());
                Egal(7, r2.SeuilEchecs, "seuil"); Egal(false, r2.NotifierAttention, "notif"); Egal("D:\\Données", r2.Chemins[0], "chemin");
            });
            Test("état : aller-retour", () =>
            {
                var e = new EtatPersistant();
                e.Lues.Add("abc");
                e.DefinirSignet("Security", 120); e.DefinirSignet("Security", 100);
                e.Dedup.Autoriser("k", T0);
                EtatPersistant e2 = EtatPersistant.Charger(e.Serialiser());
                Verifier(e2.Lues.Contains("abc"), "lues"); Egal(120L, e2.Signet("Security"), "signet ne recule pas");
                Verifier(!e2.Dedup.Autoriser("k", T0.AddMinutes(10)), "dédoublonnage conservé");
            });
            Test("signature : SHA-256 connu", () =>
                Egal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Signature.Sha256Hex(Encoding.ASCII.GetBytes("abc"))));

            Console.WriteLine();
            Console.WriteLine((reussis + echoues) + " tests : " + reussis + " réussis, " + echoues + " échoués.");
            return echoues == 0 ? 0 : 1;
        }
    }
}
