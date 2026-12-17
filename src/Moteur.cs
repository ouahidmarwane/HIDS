// 3esas - moteur : reference signee, planification des capteurs, emission des alertes, decisions, diagnostic.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Text;
using System.Threading;

namespace Esas
{
    sealed class Moteur
    {
        readonly Stockage stockage;
        readonly object verrou = new object();
        byte[] cle;
        Reference reference;
        Reglages reglages = new Reglages();
        EtatPersistant etat = new EtatPersistant();
        List<Alerte> alertes = new List<Alerte>();
        readonly CompteurRafale rafale = new CompteurRafale();

        readonly List<ICapteur> capteurs;
        readonly CapteurFichiers fichiers;
        readonly ICapteur comptes, taches, services, protections;
        SurveillanceJournaux journaux;

        readonly Dictionary<ICapteur, DateTime> echeances = new Dictionary<ICapteur, DateTime>();
        readonly Dictionary<ICapteur, DateTime> dernieres = new Dictionary<ICapteur, DateTime>();
        readonly HashSet<ICapteur> dejaAnalyses = new HashSet<ICapteur>();
        readonly AutoResetEvent reveil = new AutoResetEvent(false);
        DateTime prochaineComplete = DateTime.MinValue;
        volatile bool arret;
        volatile bool pret;

        string empreinteReference;
        FileSystemWatcher gardien;
        Timer minuterieGardien, minuterieEtat;

        public event Action<Alerte> AlerteEmise;
        public event Action EtatChange;

        public Moteur(Stockage stockage)
        {
            this.stockage = stockage;
            capteurs = CreerCapteurs(CheminsSurveilles);
            foreach (ICapteur c in capteurs)
            {
                if (c is CapteurFichiers) fichiers = (CapteurFichiers)c;
                else if (c is CapteurComptes) comptes = c;
                else if (c is CapteurTaches) taches = c;
                else if (c is CapteurServices) services = c;
                else if (c is CapteurProtections) protections = c;
            }
            minuterieEtat = new Timer(delegate { SauverEtat(); }, null, Timeout.Infinite, Timeout.Infinite);
            minuterieGardien = new Timer(VerifierReference, null, Timeout.Infinite, Timeout.Infinite);
        }

        public static List<ICapteur> CreerCapteurs(Func<List<string>> chemins)
        {
            return new List<ICapteur>
            {
                new CapteurRegistre(), new CapteurDemarrage(), new CapteurTaches(), new CapteurServices(), new CapteurWmi(),
                new CapteurFichiers(chemins), new CapteurPorts(), new CapteurConfigReseau(), new CapteurComptes(),
                new CapteurProtections(), new CapteurSoiMeme()
            };
        }

        public static Reglages ReglagesParDefaut()
        {
            var r = new Reglages();
            r.Chemins.Add(@"%SystemRoot%\System32\drivers\etc\hosts");
            string volt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Volt");
            if (Directory.Exists(volt)) r.Chemins.Add(@"%ProgramFiles%\Volt");
            return r;
        }

        List<string> CheminsSurveilles()
        {
            lock (verrou) return new List<string>(reglages.Chemins);
        }

        // ------------------------------------------------------------ demarrage / arret
        public void Demarrer()
        {
            lock (verrou)
            {
                string txt = stockage.Lire(stockage.FichierReglages);
                if (txt == null)
                {
                    reglages = ReglagesParDefaut();
                    try { stockage.EcrireAtomique(stockage.FichierReglages, reglages.Serialiser()); }
                    catch (Exception ex) { Log.Erreur("Écriture des réglages", ex); }
                }
                else reglages = Reglages.Charger(txt);
                etat = EtatPersistant.Charger(stockage.Lire(stockage.FichierEtat));
                int erreurs;
                alertes = Jsonl.Fusionner(stockage.LireLignesAlertes(20000), out erreurs);
                if (erreurs > 0) Log.Avert(erreurs + " ligne(s) illisible(s) dans alertes.jsonl");
                if (alertes.Count > 5000) alertes.RemoveRange(0, alertes.Count - 5000);
                AppliquerRafale();
            }
            var t = new Thread(Boucle);
            t.IsBackground = true;
            t.Name = "3esas-moteur";
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        public void Arreter()
        {
            arret = true;
            reveil.Set();
            foreach (ICapteur c in capteurs) { try { c.Arreter(); } catch { } }
            if (journaux != null) journaux.Dispose();
            if (gardien != null) gardien.Dispose();
            SauverEtat();
        }

        void AppliquerRafale()
        {
            rafale.Seuil = reglages.SeuilEchecs;
            rafale.Fenetre = TimeSpan.FromMinutes(reglages.FenetreEchecsMinutes);
        }

        void Boucle()
        {
            try
            {
                Initialiser();
                foreach (ICapteur c in capteurs) c.Demarrer(Demander);
                journaux = new SurveillanceJournaux();
                journaux.Evenement += SurEvenement;
                journaux.Demarrer(delegate (string j) { lock (verrou) return etat.Signet(j); });
                DemarrerGardien();
                pret = true;
                Notifier();
                while (!arret)
                {
                    TimeSpan attente;
                    ICapteur c = Prochain(out attente);
                    if (c == null) { reveil.WaitOne(attente); continue; }
                    Analyser(c);
                }
            }
            catch (Exception ex)
            {
                Log.Erreur("Le moteur de surveillance s'est arrêté", ex);
                throw;
            }
        }

        ICapteur Prochain(out TimeSpan attente)
        {
            lock (echeances)
            {
                DateTime maintenant = DateTime.UtcNow;
                if (maintenant >= prochaineComplete)
                {
                    foreach (ICapteur c in capteurs) if (!echeances.ContainsKey(c)) echeances[c] = maintenant;
                    int minutes;
                    lock (verrou) minutes = reglages.IntervalleMinutes;
                    prochaineComplete = maintenant.AddMinutes(minutes);
                }
                DateTime prochaine = prochaineComplete;
                foreach (ICapteur c in capteurs)
                {
                    if (c.PeriodeSecondes <= 0 || echeances.ContainsKey(c)) continue;
                    DateTime d;
                    dernieres.TryGetValue(c, out d);
                    DateTime due = d.AddSeconds(c.PeriodeSecondes);
                    if (due <= maintenant) echeances[c] = maintenant;
                    else if (due < prochaine) prochaine = due;
                }
                ICapteur choisi = null;
                foreach (var kv in echeances)
                {
                    if (kv.Value <= maintenant) { choisi = kv.Key; break; }
                    if (kv.Value < prochaine) prochaine = kv.Value;
                }
                if (choisi != null)
                {
                    echeances.Remove(choisi);
                    dernieres[choisi] = maintenant;
                    attente = TimeSpan.Zero;
                    return choisi;
                }
                attente = prochaine - maintenant;
                if (attente < TimeSpan.FromMilliseconds(200)) attente = TimeSpan.FromMilliseconds(200);
                if (attente > TimeSpan.FromMinutes(10)) attente = TimeSpan.FromMinutes(10);
                return null;
            }
        }

        // Appele par les observateurs temps reel : regroupe les changements des 5 dernieres secondes.
        void Demander(ICapteur c)
        {
            if (c == null) return;
            lock (echeances)
            {
                DateTime due = DateTime.UtcNow.AddSeconds(5);
                DateTime e;
                if (!echeances.TryGetValue(c, out e) || e > due) echeances[c] = due;
            }
            reveil.Set();
        }

        // ------------------------------------------------------------ reference
        void Initialiser()
        {
            bool cleCreee;
            byte[] k = Coffre.Obtenir(out cleCreee);
            Alerte integrite = null;
            Reference r = null;
            string texte = stockage.Lire(stockage.FichierReference);
            bool historique;
            lock (verrou) historique = alertes.Count > 0;
            if (texte != null)
            {
                try
                {
                    bool valide;
                    r = Reference.Charger(texte, k, out valide);
                    if (!valide)
                        integrite = AlerteIntegrite("La référence a été modifiée en dehors de 3esas (signature invalide)", "signature");
                }
                catch (Exception ex)
                {
                    Log.Erreur("Référence illisible", ex);
                    integrite = AlerteIntegrite("La référence était illisible : une nouvelle référence a été créée", "illisible");
                }
            }
            else if (historique)
                integrite = AlerteIntegrite("La référence a été supprimée en dehors de 3esas : une nouvelle a été créée", "absente");

            if (r == null) r = CreerReference();
            lock (verrou)
            {
                cle = k;
                reference = r;
                SauverReference();
            }
            if (integrite != null) Emettre(integrite);
        }

        Reference CreerReference()
        {
            int heures;
            lock (verrou) heures = reglages.ApprentissageHeures;
            var r = Reference.Nouvelle(DateTimeOffset.Now, heures);
            foreach (ICapteur c in capteurs)
            {
                try
                {
                    Instantane inst = c.Capturer();
                    foreach (var kv in inst.Elements) r.Elements[kv.Key] = kv.Value;
                }
                catch (Exception ex) { Log.Erreur("Capteur " + c.Nom + " (création de la référence)", ex); }
            }
            Log.Info("Référence créée : " + r.Elements.Count + " éléments ; apprentissage jusqu'au " + Noms.Date(r.ApprentissageJusqua));
            return r;
        }

        void SauverReference()
        {
            // appele sous verrou
            string t = reference.Serialiser(cle);
            empreinteReference = Signature.Sha256Hex(Encoding.UTF8.GetBytes(t));
            try { stockage.EcrireAtomique(stockage.FichierReference, t); }
            catch (Exception ex) { Log.Erreur("Écriture de la référence", ex); }
        }

        static Alerte AlerteIntegrite(string titre, string quoi)
        {
            var a = new Alerte();
            a.Date = DateTimeOffset.Now;
            a.Gravite = Gravite.Critique;
            a.Categorie = "Auto-protection";
            a.Capteur = "3esas";
            a.Titre = titre;
            a.Objet = "reference.json";
            a.Cle = "evt|integrite|reference-" + quoi;
            return a;
        }

        void DemarrerGardien()
        {
            gardien = new FileSystemWatcher(stockage.Dossier, "reference.json");
            gardien.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            FileSystemEventHandler h = delegate { minuterieGardien.Change(1500, Timeout.Infinite); };
            gardien.Changed += h; gardien.Created += h; gardien.Deleted += h;
            gardien.Renamed += delegate { minuterieGardien.Change(1500, Timeout.Infinite); };
            gardien.EnableRaisingEvents = true;
        }

        void VerifierReference(object _)
        {
            try
            {
                Alerte a = null;
                lock (verrou)
                {
                    string texte;
                    try { texte = stockage.Lire(stockage.FichierReference); }
                    catch (IOException) { minuterieGardien.Change(2000, Timeout.Infinite); return; }
                    if (texte == null)
                        a = AlerteIntegrite("Le fichier de référence a été supprimé en dehors de 3esas", "supprimee");
                    else if (Signature.Sha256Hex(Encoding.UTF8.GetBytes(texte)) != empreinteReference)
                        a = AlerteIntegrite("Le fichier de référence a été modifié en dehors de 3esas", "modifiee");
                    if (a != null) SauverReference(); // remet la version signee de 3esas
                }
                if (a != null) Emettre(a);
            }
            catch (Exception ex) { Log.Erreur("Vérification de la référence", ex); }
        }

        // ------------------------------------------------------------ analyses et alertes
        void Analyser(ICapteur c)
        {
            var chrono = Stopwatch.StartNew();
            Instantane inst;
            try { inst = c.Capturer(); }
            catch (Exception ex) { Log.Erreur("Capteur " + c.Nom, ex); return; }
            var aEmettre = new List<Alerte>();
            lock (verrou)
            {
                if (reference == null) return;
                bool premier = dejaAnalyses.Add(c);
                DateTimeOffset maintenant = DateTimeOffset.Now;
                bool apprentissage = reference.EnApprentissage(maintenant);
                bool modifie = false;
                foreach (Ecart e in Comparateur.Comparer(reference.Elements, inst))
                {
                    Evaluation ev = ReglesGravite.Evaluer(e);
                    if (c.Prefixe == "soi" && premier && e.Type == TypeEcart.Modification && e.Cle.StartsWith("soi|fichier|", StringComparison.Ordinal))
                    {
                        reference.Appliquer(e);
                        modifie = true;
                        Log.Info("3esas a été mis à jour : " + e.Cle);
                        continue;
                    }
                    if (ev.Silencieux || (apprentissage && c.Prefixe != "soi"))
                    {
                        reference.Appliquer(e);
                        modifie = true;
                        if (!ev.Silencieux) Log.Info("Apprentissage : " + ev.Titre + " [" + e.Cle + "]");
                        continue;
                    }
                    aEmettre.Add(ReglesGravite.VersAlerte(e, ev, c.Nom, maintenant));
                }
                if (modifie) SauverReference();
            }
            foreach (Alerte a in aEmettre) Emettre(a);
            if (chrono.ElapsedMilliseconds > 3000) Log.Info("Analyse " + c.Nom + " : " + chrono.ElapsedMilliseconds + " ms");
        }

        void SurEvenement(EvenementJournal ev)
        {
            Alerte a;
            bool apprentissage;
            lock (verrou)
            {
                etat.DefinirSignet(ev.Journal, ev.Numero);
                a = ReglesEvenements.Evaluer(ev, rafale);
                apprentissage = reference != null && reference.EnApprentissage(DateTimeOffset.Now);
            }
            minuterieEtat.Change(3000, Timeout.Infinite);
            if (ev.Journal == ReglesEvenements.JournalSecurite)
            {
                if (ev.Id == 4720 || ev.Id == 4732 || ev.Id == 4728 || ev.Id == 4756) Demander(comptes);
                else if (ev.Id == 4698) Demander(taches);
            }
            else if (ev.Journal == ReglesEvenements.JournalSysteme && ev.Id == 7045) Demander(services);
            else if (ev.Journal == SurveillanceJournaux.JournalPareFeu || ev.Id == 5007) Demander(protections);
            if (a == null) return;
            if (apprentissage && a.Gravite != Gravite.Critique)
            {
                Log.Info("Apprentissage (événement) : " + a.Titre);
                return;
            }
            Emettre(a);
        }

        void Emettre(Alerte a)
        {
            lock (verrou)
            {
                if (!a.EstEcart && reference != null && reference.EstAutorise(a.Cle)) return;
                if (!Decisions.DoitEmettre(a, alertes, etat.Dedup, DateTimeOffset.Now)) return;
                alertes.Add(a);
                if (alertes.Count > 5000) alertes.RemoveRange(0, alertes.Count - 5000);
                try { stockage.AjouterAlerte(Jsonl.LigneAlerte(a)); }
                catch (Exception ex) { Log.Erreur("Écriture de alertes.jsonl", ex); }
            }
            minuterieEtat.Change(3000, Timeout.Infinite);
            Log.Info("Alerte " + Noms.DeGravite(a.Gravite) + " : " + a.Titre + " | " + a.Objet);
            Action<Alerte> h = AlerteEmise;
            if (h != null) h(a);
        }

        void SauverEtat()
        {
            try
            {
                lock (verrou)
                {
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    foreach (Alerte a in alertes) ids.Add(a.Id);
                    etat.Lues.RemoveWhere(delegate (string id) { return !ids.Contains(id); });
                    etat.Dedup.Purger(DateTimeOffset.Now);
                    stockage.EcrireAtomique(stockage.FichierEtat, etat.Serialiser());
                }
            }
            catch (Exception ex) { Log.Erreur("Écriture de l'état", ex); }
        }

        void Notifier()
        {
            Action h = EtatChange;
            if (h != null) h();
        }

        // ------------------------------------------------------------ API pour l'interface
        public bool Pret { get { return pret; } }
        public string DossierDonnees { get { return stockage.Dossier; } }

        public IList<string> JournauxIndisponibles
        {
            get { return journaux == null ? new List<string>() : new List<string>(journaux.Indisponibles); }
        }

        public List<Alerte> Alertes()
        {
            lock (verrou) return new List<Alerte>(alertes);
        }

        public HashSet<string> Lues()
        {
            lock (verrou) return new HashSet<string>(etat.Lues);
        }

        public Gravite? PireNonLue()
        {
            lock (verrou) return Decisions.PireNonLue(alertes, etat.Lues);
        }

        public void MarquerLues(IEnumerable<string> ids)
        {
            bool change = false;
            lock (verrou) foreach (string id in ids) change |= etat.Lues.Add(id);
            if (!change) return;
            minuterieEtat.Change(3000, Timeout.Infinite);
            Notifier();
        }

        public void Decider(string id, bool cEstMoi)
        {
            Alerte a;
            lock (verrou)
            {
                a = alertes.Find(delegate (Alerte x) { return x.Id == id; });
                if (a == null || reference == null) return;
                DateTimeOffset maintenant = DateTimeOffset.Now;
                var concernees = new List<Alerte> { a };
                if (cEstMoi && a.EstEcart)
                    foreach (Alerte x in alertes)
                        if (x != a && x.Statut != Statuts.Autorisee && x.CleDedup == a.CleDedup) concernees.Add(x);
                if (cEstMoi)
                {
                    Decisions.Autoriser(reference, a, maintenant);
                    SauverReference();
                }
                foreach (Alerte x in concernees)
                {
                    x.Statut = cEstMoi ? Statuts.Autorisee : Statuts.Gardee;
                    etat.Lues.Add(x.Id);
                    try { stockage.AjouterAlerte(Jsonl.LigneDecision(x.Id, x.Statut, maintenant)); }
                    catch (Exception ex) { Log.Erreur("Écriture d'une décision", ex); }
                }
            }
            Log.Info((cEstMoi ? "C'est moi" : "Alerte gardée") + " : " + a.Titre);
            minuterieEtat.Change(3000, Timeout.Infinite);
            Notifier();
        }

        public Reglages LireReglages()
        {
            lock (verrou) return Reglages.Charger(reglages.Serialiser());
        }

        public void EnregistrerReglages(Reglages r)
        {
            lock (verrou)
            {
                reglages = r;
                stockage.EcrireAtomique(stockage.FichierReglages, r.Serialiser());
                AppliquerRafale();
            }
            Log.Info("Réglages enregistrés.");
            if (fichiers != null && pret)
            {
                fichiers.Reconfigurer(Demander);
                Demander(fichiers);
            }
            Notifier();
        }

        public DateTimeOffset? FinApprentissage
        {
            get { lock (verrou) return reference == null ? (DateTimeOffset?)null : reference.ApprentissageJusqua; }
        }

        public void TerminerApprentissage()
        {
            lock (verrou)
            {
                if (reference == null) return;
                reference.ApprentissageJusqua = DateTimeOffset.Now;
                SauverReference();
            }
            Log.Info("Apprentissage terminé à la demande.");
            Notifier();
        }

        public void RelancerApprentissage()
        {
            lock (verrou)
            {
                if (reference == null) return;
                reference.ApprentissageJusqua = DateTimeOffset.Now.AddHours(Math.Max(1, reglages.ApprentissageHeures));
                SauverReference();
            }
            Log.Info("Apprentissage relancé.");
            Notifier();
        }

        public void AnalyserTout()
        {
            lock (echeances) foreach (ICapteur c in capteurs) echeances[c] = DateTime.UtcNow;
            reveil.Set();
        }

        public void ExporterCsv(string chemin)
        {
            var sb = new StringBuilder();
            sb.Append(Csv.Entete).Append("\r\n");
            foreach (Alerte a in Alertes()) sb.Append(Csv.Ligne(a)).Append("\r\n");
            File.WriteAllText(chemin, sb.ToString(), new UTF8Encoding(true));
        }
    }

    // ------------------------------------------------------------ 3esas.exe --diagnostic : lit tout une fois, n'alerte pas
    static class Diagnostic
    {
        public static int Executer(Stockage s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("3esas " + EsasApp.Version + " - diagnostic du " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Administrateur : " + (EsasApp.EstAdministrateur() ? "oui" : "non (surveillance partielle)"));
            sb.AppendLine("Données : " + s.Dossier);
            string txt = s.Lire(s.FichierReglages);
            Reglages r = txt == null ? Moteur.ReglagesParDefaut() : Reglages.Charger(txt);
            foreach (ICapteur c in Moteur.CreerCapteurs(delegate { return r.Chemins; }))
            {
                var chrono = Stopwatch.StartNew();
                try
                {
                    Instantane inst = c.Capturer();
                    bool partiel = !inst.Complet || inst.ZonesIncompletes.Count > 0;
                    sb.AppendLine();
                    sb.AppendLine("== " + c.Nom + " : " + inst.Elements.Count + " éléments, " + chrono.ElapsedMilliseconds + " ms" + (partiel ? ", lecture partielle" : ""));
                    var cles = new List<string>(inst.Elements.Keys);
                    cles.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (string k in cles) sb.AppendLine("   " + k + " = " + inst.Elements[k].Replace("\n", " | "));
                    foreach (string z in inst.ZonesIncompletes) sb.AppendLine("   (illisible) " + z);
                }
                catch (Exception ex)
                {
                    sb.AppendLine();
                    sb.AppendLine("== " + c.Nom + " : ERREUR " + ex.Message);
                }
            }
            sb.AppendLine();
            sb.AppendLine("== Journaux d'événements");
            foreach (string j in new[] { ReglesEvenements.JournalSecurite, ReglesEvenements.JournalSysteme, ReglesEvenements.JournalDefender, SurveillanceJournaux.JournalPareFeu })
            {
                try
                {
                    var q = new EventLogQuery(j, PathType.LogName);
                    q.ReverseDirection = true;
                    using (var lecteur = new EventLogReader(q))
                    using (EventRecord e = lecteur.ReadEvent())
                        sb.AppendLine("   " + j + " : lisible");
                }
                catch (Exception ex) { sb.AppendLine("   " + j + " : INACCESSIBLE (" + ex.Message + ")"); }
            }
            File.WriteAllText(s.FichierDiagnostic, sb.ToString(), new UTF8Encoding(true));
            Log.Info("Diagnostic écrit : " + s.FichierDiagnostic);
            System.Windows.Forms.MessageBox.Show("Diagnostic écrit dans :\n" + s.FichierDiagnostic, "3esas",
                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
            return 0;
        }
    }
}
