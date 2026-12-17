// LOGIC-BEGIN
// 3esas - Logic (suite) : gravite des ecarts, evenements, deduplication, reglages, etat.
// Aucune dependance a Windows.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Esas
{
    public sealed class Evaluation
    {
        public Gravite Gravite;
        public string Categorie;
        public string Titre;
        public bool Silencieux;

        public Evaluation(Gravite g, string categorie, string titre)
        {
            Gravite = g; Categorie = categorie; Titre = titre;
        }

        public static Evaluation Silence(string categorie, string titre)
        {
            var e = new Evaluation(Gravite.Info, categorie, titre);
            e.Silencieux = true;
            return e;
        }
    }

    public static class ReglesGravite
    {
        static readonly string[] ExtensionsScript = { ".vbs", ".vbe", ".js", ".jse", ".wsf", ".bat", ".cmd", ".ps1", ".hta", ".scr", ".pif", ".com" };

        static readonly HashSet<string> ServicesSecurite = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WinDefend", "mpssvc", "wscsvc", "EventLog", "Sense", "WdNisSvc", "BFE", "SecurityHealthService", "Schedule", "wuauserv"
        };

        public static Evaluation Evaluer(Ecart e)
        {
            string[] p = (e.Cle ?? "").Split('|');
            string pre = p[0].ToLowerInvariant();
            string val = e.Apres ?? "";
            bool present = e.Type != TypeEcart.Suppression;
            bool suspect = present && Chemins.Suspect(val);
            string dernier = p.Length > 1 ? p[p.Length - 1] : e.Cle;
            const Gravite I = Gravite.Info, A = Gravite.Attention, C = Gravite.Critique;

            switch (pre)
            {
                case "reg":
                {
                    string chemin = p.Length > 1 ? p[1].ToLowerInvariant() : "";
                    if (chemin.Contains("\\winlogon"))
                        return present ? new Evaluation(C, "Persistance", "Winlogon modifié (" + dernier + ")")
                                       : new Evaluation(A, "Persistance", "Valeur Winlogon supprimée (" + dernier + ")");
                    if (chemin.Contains("image file execution options") || chemin.Contains("silentprocessexit"))
                        return present ? new Evaluation(C, "Persistance", "Détournement de programme (IFEO) : " + Noms.DernierSegment(p.Length > 1 ? p[1] : ""))
                                       : Evaluation.Silence("Persistance", "Détournement IFEO retiré");
                    if (chemin.EndsWith("\\windows nt\\currentversion\\windows"))
                    {
                        string v = val.Trim();
                        if (string.Equals(dernier, "LoadAppInit_DLLs", StringComparison.OrdinalIgnoreCase))
                            return v == "1" ? new Evaluation(A, "Persistance", "Chargement AppInit_DLLs activé")
                                            : new Evaluation(I, "Persistance", "Chargement AppInit_DLLs désactivé");
                        if (!present || v.Length == 0) return new Evaluation(I, "Persistance", "AppInit_DLLs vidé");
                        return new Evaluation(C, "Persistance", "AppInit_DLLs : DLL chargée dans tous les programmes");
                    }
                    if (!present) return new Evaluation(I, "Persistance", "Programme retiré du démarrage : " + dernier);
                    return new Evaluation(suspect ? C : A, "Persistance",
                        (e.Type == TypeEcart.Ajout ? "Nouveau programme au démarrage : " : "Programme de démarrage modifié : ") + dernier);
                }
                case "demarrage":
                {
                    if (!present) return new Evaluation(I, "Persistance", "Fichier retiré du dossier Démarrage : " + dernier);
                    bool script = false;
                    string bas = dernier.ToLowerInvariant();
                    foreach (string x in ExtensionsScript) if (bas.EndsWith(x)) script = true;
                    if (e.Type == TypeEcart.Ajout)
                        return new Evaluation(script || suspect ? C : A, "Persistance", "Nouveau fichier dans le dossier Démarrage : " + dernier);
                    return new Evaluation(suspect ? C : A, "Persistance", "Fichier du dossier Démarrage modifié : " + dernier);
                }
                case "tache":
                {
                    string nom = p.Length > 1 ? p[1] : dernier;
                    bool microsoft = nom.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase);
                    if (!present)
                        return microsoft ? Evaluation.Silence("Persistance", "Tâche Microsoft supprimée : " + nom)
                                         : new Evaluation(I, "Persistance", "Tâche planifiée supprimée : " + nom);
                    string exec = Champs.Valeur(val, "exec");
                    bool systeme = exec.Length == 0 || Chemins.EmplacementSysteme(exec);
                    Gravite g = suspect ? C : (microsoft && systeme ? I : A);
                    return new Evaluation(g, "Persistance",
                        (e.Type == TypeEcart.Ajout ? "Nouvelle tâche planifiée : " : "Tâche planifiée modifiée : ") + nom);
                }
                case "svc":
                {
                    string nom = p.Length > 1 ? p[1] : dernier;
                    if (!present) return new Evaluation(I, "Services", "Service supprimé : " + nom);
                    var apres = Champs.Lire(val);
                    if (e.Type == TypeEcart.Ajout)
                    {
                        int type;
                        string ts;
                        apres.TryGetValue("type", out ts);
                        int.TryParse(ts, NumberStyles.Integer, CultureInfo.InvariantCulture, out type);
                        bool pilote = (type & 3) != 0;
                        return new Evaluation(suspect ? C : A, "Services", (pilote ? "Nouveau pilote : " : "Nouveau service : ") + nom);
                    }
                    var avant = Champs.Lire(e.Avant);
                    if (Diff(avant, apres, "image") || Diff(avant, apres, "dll"))
                        return new Evaluation(suspect ? C : A, "Services", "Programme du service modifié : " + nom);
                    if (Diff(avant, apres, "start"))
                    {
                        string s;
                        apres.TryGetValue("start", out s);
                        if (ServicesSecurite.Contains(nom) && s == "4")
                            return new Evaluation(C, "Services", "Service de sécurité désactivé : " + nom);
                        return new Evaluation(I, "Services", "Type de démarrage modifié : " + nom);
                    }
                    return new Evaluation(I, "Services", "Service modifié : " + nom);
                }
                case "wmi":
                    return present ? new Evaluation(C, "Persistance", "Abonnement WMI permanent : " + dernier)
                                   : new Evaluation(I, "Persistance", "Abonnement WMI supprimé : " + dernier);
                case "fichier":
                {
                    string chemin = p.Length > 1 ? p[1] : dernier;
                    bool hosts = chemin.EndsWith("\\hosts", StringComparison.OrdinalIgnoreCase);
                    if (e.Type == TypeEcart.Ajout) return new Evaluation(I, "Intégrité", "Nouveau fichier : " + chemin);
                    if (!present) return new Evaluation(A, "Intégrité", "Fichier surveillé supprimé : " + chemin);
                    return new Evaluation(A, "Intégrité", hosts ? "Fichier hosts modifié" : "Fichier surveillé modifié : " + chemin);
                }
                case "port":
                {
                    if (!present) return Evaluation.Silence("Réseau", "Port fermé");
                    string proto = p.Length > 1 ? p[1].ToUpperInvariant() : "";
                    string prog = p.Length > 2 ? Noms.DernierSegment(p[2]) : "";
                    string port = p.Length > 3 ? (p[3] == "dyn" ? "ports dynamiques" : "port " + p[3]) : "ports";
                    bool local = Chemins.EstBoucleLocale(val);
                    string titre = proto + " " + port + " (" + prog + ")";
                    if (e.Type == TypeEcart.Ajout)
                        return local ? new Evaluation(I, "Réseau", "Nouveau port local : " + titre)
                                     : new Evaluation(A, "Réseau", "Nouveau port en écoute : " + titre);
                    if (!local && Chemins.EstBoucleLocale(e.Avant))
                        return new Evaluation(A, "Réseau", "Port désormais ouvert sur le réseau : " + titre);
                    return Evaluation.Silence("Réseau", "Adresses d'écoute modifiées : " + titre);
                }
                case "net":
                {
                    string sous = p.Length > 1 ? p[1].ToLowerInvariant() : "";
                    if (sous == "dns")
                        return present ? new Evaluation(A, "Réseau", "Serveurs DNS modifiés")
                                       : new Evaluation(I, "Réseau", "Serveurs DNS manuels retirés");
                    bool actif = Champs.Valeur(val, "actif") == "1" || Champs.Valeur(val, "pac").Length > 0
                                 || val.StartsWith("proxy=", StringComparison.Ordinal);
                    return present && actif ? new Evaluation(A, "Réseau", "Proxy système modifié")
                                            : new Evaluation(I, "Réseau", "Proxy système désactivé");
                }
                case "cpt":
                {
                    string sous = p.Length > 1 ? p[1].ToLowerInvariant() : "";
                    if (sous == "admin")
                    {
                        if (e.Type == TypeEcart.Ajout) return new Evaluation(C, "Comptes", "Nouveau membre du groupe Administrateurs : " + val);
                        if (!present) return new Evaluation(A, "Comptes", "Retiré du groupe Administrateurs : " + e.Avant);
                        return new Evaluation(I, "Comptes", "Membre Administrateurs renommé : " + val);
                    }
                    if (e.Type == TypeEcart.Ajout) return new Evaluation(A, "Comptes", "Nouveau compte local : " + dernier);
                    if (!present) return new Evaluation(I, "Comptes", "Compte local supprimé : " + dernier);
                    if (Champs.Valeur(val, "actif") == "1" && Champs.Valeur(e.Avant, "actif") == "0")
                        return new Evaluation(A, "Comptes", "Compte réactivé : " + dernier);
                    return new Evaluation(I, "Comptes", "Compte modifié : " + dernier);
                }
                case "prot":
                {
                    string sous = p.Length > 1 ? p[1].ToLowerInvariant() : "";
                    if (sous == "parefeu")
                    {
                        if (!present) return new Evaluation(A, "Protections", "État du pare-feu illisible : " + dernier);
                        return val == "0" ? new Evaluation(C, "Protections", "Pare-feu Windows désactivé (profil " + dernier + ")")
                                          : new Evaluation(I, "Protections", "Pare-feu Windows activé (profil " + dernier + ")");
                    }
                    if (sous == "av")
                    {
                        if (!present) return new Evaluation(A, "Protections", "Antivirus retiré du Centre de sécurité : " + dernier);
                        if (Champs.Valeur(val, "actif") == "0") return new Evaluation(C, "Protections", "Antivirus désactivé : " + dernier);
                        if (Champs.Valeur(val, "ajour") == "0") return new Evaluation(A, "Protections", "Antivirus pas à jour : " + dernier);
                        return new Evaluation(I, "Protections", "Antivirus actif : " + dernier);
                    }
                    if (sous == "exclusion")
                        return present ? new Evaluation(C, "Protections", "Exclusion Defender ajoutée : " + dernier)
                                       : new Evaluation(I, "Protections", "Exclusion Defender retirée : " + dernier);
                    return new Evaluation(A, "Protections", "Protection modifiée : " + dernier);
                }
                case "soi":
                    if (e.Type == TypeEcart.Ajout) return Evaluation.Silence("Auto-protection", "3esas : " + dernier);
                    return new Evaluation(C, "Auto-protection",
                        "3esas : " + (present ? "élément modifié : " : "élément supprimé : ") + dernier);
                default:
                    return new Evaluation(A, "Divers", "Changement détecté : " + e.Cle);
            }
        }

        static bool Diff(Dictionary<string, string> a, Dictionary<string, string> b, string cle)
        {
            string x, y;
            a.TryGetValue(cle, out x);
            b.TryGetValue(cle, out y);
            return !string.Equals(x ?? "", y ?? "", StringComparison.OrdinalIgnoreCase);
        }

        public static Alerte VersAlerte(Ecart e, Evaluation ev, string capteur, DateTimeOffset date)
        {
            var a = new Alerte();
            a.Date = date;
            a.Gravite = ev.Gravite;
            a.Categorie = ev.Categorie;
            a.Capteur = capteur;
            a.Titre = ev.Titre;
            string[] p = e.Cle.Split('|');
            a.Objet = p.Length > 1 ? string.Join(" | ", p, 1, p.Length - 1) : e.Cle;
            a.Avant = e.Avant;
            a.Apres = e.Apres;
            a.Cle = e.Cle;
            string exe = Chemins.ExtraireExecutable(Champs.Valeur(e.Apres ?? e.Avant, "exec"));
            if (exe.Length == 0 && e.Apres != null && e.Apres.IndexOf('=') < 0) exe = Chemins.ExtraireExecutable(e.Apres);
            a.Cause = exe.Length > 0 ? "Programme : " + exe : "";
            return a;
        }
    }

    // ------------------------------------------------------------ Evenements des journaux
    public sealed class EvenementJournal
    {
        public string Journal = "";
        public int Id;
        public DateTimeOffset Date;
        public long Numero;
        public readonly Dictionary<string, string> Donnees = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string D(string cle)
        {
            string v;
            return Donnees.TryGetValue(cle, out v) && v != null ? v : "";
        }
    }

    public sealed class CompteurRafale
    {
        readonly Queue<DateTimeOffset> dates = new Queue<DateTimeOffset>();
        public int Seuil = 5;
        public TimeSpan Fenetre = TimeSpan.FromMinutes(10);
        public int DernierTotal;

        public bool Enregistrer(DateTimeOffset t)
        {
            dates.Enqueue(t);
            while (dates.Count > 0 && dates.Peek() < t - Fenetre) dates.Dequeue();
            if (dates.Count >= Math.Max(1, Seuil))
            {
                DernierTotal = dates.Count;
                dates.Clear();
                return true;
            }
            return false;
        }
    }

    public static class ReglesEvenements
    {
        public const string JournalSecurite = "Security";
        public const string JournalSysteme = "System";
        public const string JournalDefender = "Microsoft-Windows-Windows Defender/Operational";
        public const string SidAdministrateurs = "S-1-5-32-544";

        public static Alerte Evaluer(EvenementJournal e, CompteurRafale rafale)
        {
            const Gravite I = Gravite.Info, A = Gravite.Attention, C = Gravite.Critique;
            string j = e.Journal ?? "";
            if (string.Equals(j, JournalSecurite, StringComparison.OrdinalIgnoreCase))
            {
                switch (e.Id)
                {
                    case 4720:
                        return Nouvelle(e, A, "Comptes", "Compte local créé : " + e.D("TargetUserName"), e.D("TargetUserName"),
                            null, e.D("TargetUserName"), Qui(e), "evt|4720|" + e.D("TargetUserName"));
                    case 4732:
                    {
                        string membre = Membre(e);
                        if (string.Equals(e.D("TargetSid"), SidAdministrateurs, StringComparison.OrdinalIgnoreCase))
                            return Nouvelle(e, C, "Comptes", "Ajout au groupe Administrateurs : " + membre, e.D("TargetUserName"),
                                null, membre, Qui(e), "evt|4732|" + e.D("MemberSid"));
                        return Nouvelle(e, I, "Comptes", "Ajout au groupe local " + e.D("TargetUserName") + " : " + membre,
                            e.D("TargetUserName"), null, membre, Qui(e), "evt|4732|" + e.D("TargetSid") + "|" + e.D("MemberSid"));
                    }
                    case 4728:
                    case 4756:
                    {
                        string membre = Membre(e);
                        return Nouvelle(e, A, "Comptes", "Ajout au groupe " + e.D("TargetUserName") + " : " + membre,
                            e.D("TargetUserName"), null, membre, Qui(e), "evt|" + e.Id + "|" + e.D("TargetSid") + "|" + e.D("MemberSid"));
                    }
                    case 4625:
                        if (rafale == null || !rafale.Enregistrer(e.Date)) return null;
                        return Nouvelle(e, A, "Comptes",
                            "Échecs de connexion en rafale : " + rafale.DernierTotal + " en " +
                            ((int)rafale.Fenetre.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min",
                            "Compte : " + e.D("TargetUserName"), null, null,
                            "Adresse : " + Vide(e.D("IpAddress")) + ", processus : " + Vide(e.D("ProcessName")), "evt|4625");
                    case 4698:
                        return Nouvelle(e, I, "Persistance", "Tâche planifiée créée : " + e.D("TaskName"), e.D("TaskName"),
                            null, null, Qui(e), "evt|4698|" + e.D("TaskName"));
                    case 1102:
                        return Nouvelle(e, C, "Journal", "Journal Sécurité effacé", "Security", null, null, Qui(e), "evt|1102");
                }
                return null;
            }
            if (string.Equals(j, JournalSysteme, StringComparison.OrdinalIgnoreCase))
            {
                if (e.Id == 7045)
                {
                    string image = e.D("ImagePath");
                    return Nouvelle(e, Chemins.Suspect(image) ? C : I, "Services", "Service installé : " + e.D("ServiceName"),
                        e.D("ServiceName"), null, image, "Compte : " + Vide(e.D("AccountName")), "evt|7045|" + e.D("ServiceName"));
                }
                if (e.Id == 104)
                    return Nouvelle(e, A, "Journal", "Journal d'événements effacé : " + e.D("Channel"), e.D("Channel"),
                        null, null, Qui(e), "evt|104|" + e.D("Channel"));
                return null;
            }
            if (string.Equals(j, JournalDefender, StringComparison.OrdinalIgnoreCase))
            {
                switch (e.Id)
                {
                    case 5001:
                        return Nouvelle(e, C, "Protections", "Defender : protection en temps réel désactivée", "Defender",
                            null, null, "", "evt|5001");
                    case 5010:
                    case 5012:
                        return Nouvelle(e, A, "Protections", "Defender : analyse désactivée", "Defender", null, null, "", "evt|" + e.Id);
                    case 1116:
                    case 1117:
                    {
                        string menace = e.D("Threat Name");
                        string chemin = e.D("Path");
                        return Nouvelle(e, C, "Protections",
                            (e.Id == 1116 ? "Defender : menace détectée : " : "Defender : action sur une menace : ") + menace,
                            chemin, null, e.D("Action Name"), "Processus : " + Vide(e.D("Process Name")) + ", utilisateur : " + Vide(e.D("Detection User")),
                            "evt|" + e.Id + "|" + menace + "|" + chemin);
                    }
                    case 5007:
                    {
                        string nv = e.D("New Value");
                        if (nv.IndexOf("\\Exclusions\\", StringComparison.OrdinalIgnoreCase) < 0) return null;
                        return Nouvelle(e, C, "Protections", "Defender : exclusion ajoutée", "Defender", Vide(e.D("Old Value")), nv, "",
                            "evt|5007|" + nv);
                    }
                }
            }
            return null;
        }

        static string Membre(EvenementJournal e)
        {
            string n = e.D("MemberName");
            return n.Length > 0 && n != "-" ? n : e.D("MemberSid");
        }

        static string Qui(EvenementJournal e)
        {
            string u = e.D("SubjectUserName");
            if (u.Length == 0 || u == "-") return "";
            string d = e.D("SubjectDomainName");
            return "Par : " + (d.Length > 0 && d != "-" ? d + "\\" : "") + u;
        }

        static string Vide(string s) { return string.IsNullOrEmpty(s) || s == "-" ? "inconnu" : s; }

        static Alerte Nouvelle(EvenementJournal e, Gravite g, string categorie, string titre, string objet,
                               string avant, string apres, string cause, string cle)
        {
            var a = new Alerte();
            a.Date = e.Date;
            a.Gravite = g;
            a.Categorie = categorie;
            a.Capteur = "Journal " + e.Journal + " (" + e.Id.ToString(CultureInfo.InvariantCulture) + ")";
            a.Titre = titre;
            a.Objet = objet ?? "";
            a.Avant = avant;
            a.Apres = apres;
            a.Cause = cause ?? "";
            a.Cle = cle;
            return a;
        }
    }

    // ------------------------------------------------------------ Deduplication et decisions
    public sealed class Dedoublonneur
    {
        readonly Dictionary<string, DateTimeOffset> derniers = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        public TimeSpan Fenetre = TimeSpan.FromHours(1);

        public bool Autoriser(string cle, DateTimeOffset maintenant)
        {
            DateTimeOffset d;
            if (derniers.TryGetValue(cle, out d) && maintenant >= d && maintenant - d < Fenetre) return false;
            derniers[cle] = maintenant;
            if (derniers.Count > 5000) Purger(maintenant);
            return true;
        }

        public void Purger(DateTimeOffset maintenant)
        {
            var vieux = new List<string>();
            foreach (var kv in derniers) if (maintenant - kv.Value >= Fenetre) vieux.Add(kv.Key);
            foreach (string k in vieux) derniers.Remove(k);
        }

        public int Nombre { get { return derniers.Count; } }

        public SortedDictionary<string, string> Exporter()
        {
            var r = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in derniers) r[kv.Key] = Noms.Date(kv.Value);
            return r;
        }

        public void Importer(IDictionary<string, object> d)
        {
            if (d == null) return;
            foreach (var kv in d)
            {
                DateTimeOffset t = Noms.LireDate(kv.Value as string, DateTimeOffset.MinValue);
                if (t != DateTimeOffset.MinValue) derniers[kv.Key] = t;
            }
        }
    }

    public static class Decisions
    {
        // Un ecart deja signale (non autorise) n'est pas re-signale ; sinon au plus une fois par heure.
        public static bool DoitEmettre(Alerte a, IEnumerable<Alerte> existantes, Dedoublonneur d, DateTimeOffset maintenant)
        {
            if (a.EstEcart)
                foreach (Alerte x in existantes)
                    if (x.Statut != Statuts.Autorisee && x.CleDedup == a.CleDedup) return false;
            return d.Autoriser(a.CleDedup, maintenant);
        }

        public static void Autoriser(Reference r, Alerte a, DateTimeOffset maintenant)
        {
            if (a.EstEcart)
            {
                if (a.Apres == null) r.Elements.Remove(a.Cle);
                else r.Elements[a.Cle] = a.Apres;
            }
            else if (!a.Cle.StartsWith("evt|integrite|", StringComparison.Ordinal))
                r.AjouterRegle(a.Cle, maintenant); // les alertes d'integrite de 3esas ne sont jamais mises en liste blanche
        }

        public static Gravite? PireNonLue(IEnumerable<Alerte> alertes, ICollection<string> lues)
        {
            Gravite? pire = null;
            foreach (Alerte a in alertes)
            {
                if (a.Statut != Statuts.Nouvelle || lues.Contains(a.Id)) continue;
                if (pire == null || a.Gravite > pire.Value) pire = a.Gravite;
            }
            return pire;
        }
    }

    // ------------------------------------------------------------ Reglages et etat
    public sealed class Reglages
    {
        public List<string> Chemins = new List<string>();
        public int SeuilEchecs = 5;
        public int FenetreEchecsMinutes = 10;
        public int ApprentissageHeures = 24;
        public int IntervalleMinutes = 15;
        public bool NotifierAttention = true;

        public string Serialiser()
        {
            return Json.Ecrire(new ObjetJson()
                .Ajouter("version", 1)
                .Ajouter("chemins", Chemins)
                .Ajouter("seuilEchecs", SeuilEchecs)
                .Ajouter("fenetreEchecsMinutes", FenetreEchecsMinutes)
                .Ajouter("apprentissageHeures", ApprentissageHeures)
                .Ajouter("intervalleMinutes", IntervalleMinutes)
                .Ajouter("notifierAttention", NotifierAttention));
        }

        public static Reglages Charger(string json)
        {
            var r = new Reglages();
            if (string.IsNullOrWhiteSpace(json)) return r;
            IDictionary<string, object> d;
            try { d = Json.Lire(json) as IDictionary<string, object>; }
            catch (FormatException) { return r; }
            if (d == null) return r;
            object c;
            if (d.TryGetValue("chemins", out c) && c is List<object>)
                foreach (object o in (List<object>)c)
                {
                    string s = o as string;
                    if (!string.IsNullOrWhiteSpace(s) && !r.Chemins.Contains(s.Trim())) r.Chemins.Add(s.Trim());
                }
            r.SeuilEchecs = Borner(Json.Entier(d, "seuilEchecs", 5), 2, 100);
            r.FenetreEchecsMinutes = Borner(Json.Entier(d, "fenetreEchecsMinutes", 10), 1, 1440);
            r.ApprentissageHeures = Borner(Json.Entier(d, "apprentissageHeures", 24), 0, 720);
            r.IntervalleMinutes = Borner(Json.Entier(d, "intervalleMinutes", 15), 5, 240);
            r.NotifierAttention = Json.Booleen(d, "notifierAttention", true);
            return r;
        }

        public static int Borner(long v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return (int)v;
        }
    }

    public sealed class EtatPersistant
    {
        public readonly HashSet<string> Lues = new HashSet<string>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, string> Signets = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dedoublonneur Dedup = new Dedoublonneur();

        public long Signet(string journal)
        {
            string s;
            long v;
            if (Signets.TryGetValue(journal, out s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        public void DefinirSignet(string journal, long numero)
        {
            if (numero > Signet(journal)) Signets[journal] = numero.ToString(CultureInfo.InvariantCulture);
        }

        public string Serialiser()
        {
            var lues = new List<string>(Lues);
            lues.Sort(StringComparer.Ordinal);
            return Json.Ecrire(new ObjetJson().Ajouter("lues", lues).Ajouter("signets", Signets).Ajouter("dedup", Dedup.Exporter()));
        }

        public static EtatPersistant Charger(string json)
        {
            var e = new EtatPersistant();
            if (string.IsNullOrWhiteSpace(json)) return e;
            IDictionary<string, object> d;
            try { d = Json.Lire(json) as IDictionary<string, object>; }
            catch (FormatException) { return e; }
            if (d == null) return e;
            object o;
            if (d.TryGetValue("lues", out o) && o is List<object>)
                foreach (object x in (List<object>)o) { string s = x as string; if (s != null) e.Lues.Add(s); }
            if (d.TryGetValue("signets", out o) && o is IDictionary<string, object>)
                foreach (var kv in (IDictionary<string, object>)o) { string s = kv.Value as string; if (s != null) e.Signets[kv.Key] = s; }
            if (d.TryGetValue("dedup", out o)) e.Dedup.Importer(o as IDictionary<string, object>);
            return e;
        }
    }
}
// LOGIC-END
