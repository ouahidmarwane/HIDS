// 3esas - capteurs de persistance : registre, dossiers Demarrage, taches planifiees, services, WMI, auto-protection.
// Tous en lecture seule.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Xml;
using Microsoft.Win32;

namespace Esas
{
    interface ICapteur
    {
        string Nom { get; }
        string Prefixe { get; }
        int PeriodeSecondes { get; }        // 0 = seulement l'analyse complete periodique
        Instantane Capturer();
        void Demarrer(Action<ICapteur> changement);
        void Arreter();
    }

    abstract class CapteurBase : ICapteur
    {
        Action<ICapteur> rappel;
        protected readonly List<IDisposable> ressources = new List<IDisposable>();

        public abstract string Nom { get; }
        public abstract string Prefixe { get; }
        public virtual int PeriodeSecondes { get { return 0; } }
        public abstract Instantane Capturer();

        public void Demarrer(Action<ICapteur> changement)
        {
            rappel = changement;
            try { Observer(); }
            catch (Exception ex) { Log.Erreur("Surveillance en temps réel indisponible pour " + Nom, ex); }
        }

        protected virtual void Observer() { }

        public virtual void Arreter()
        {
            foreach (IDisposable d in ressources) { try { d.Dispose(); } catch { } }
            ressources.Clear();
        }

        protected void Signaler()
        {
            Action<ICapteur> r = rappel;
            if (r != null) r(this);
        }

        protected void ObserverDossier(string dossier, string filtre, bool sousDossiers)
        {
            if (!Directory.Exists(dossier)) return;
            var w = new FileSystemWatcher(dossier, filtre);
            w.IncludeSubdirectories = sousDossiers;
            w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size;
            w.InternalBufferSize = 32768;
            FileSystemEventHandler h = delegate { Signaler(); };
            w.Created += h; w.Changed += h; w.Deleted += h;
            w.Renamed += delegate { Signaler(); };
            w.Error += delegate (object s, ErrorEventArgs e) { Log.Erreur("Observateur de " + dossier, e.GetException()); Signaler(); };
            w.EnableRaisingEvents = true;
            ressources.Add(w);
        }

        protected static RegistryKey Ruche(RegistryHive h)
        {
            return RegistryKey.OpenBaseKey(h, RegistryView.Registry64);
        }

        protected static string TexteValeur(object v)
        {
            if (v == null) return "";
            string s = v as string;
            if (s != null) return s;
            var t = v as string[];
            if (t != null) return string.Join(" ", t);
            var b = v as byte[];
            if (b != null) return BitConverter.ToString(b).Replace("-", "");
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }

    // Surveille des cles du registre via RegNotifyChangeKeyValue (pas de scrutation).
    sealed class ObservateurRegistre : IDisposable
    {
        readonly List<RegistryKey> cles = new List<RegistryKey>();
        readonly List<bool> sousArbres = new List<bool>();
        readonly List<int> filtres = new List<int>();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Action rappel;
        readonly string nom;

        public ObservateurRegistre(string nom, Action rappel) { this.nom = nom; this.rappel = rappel; }

        public void Ajouter(RegistryHive ruche, string chemin, bool sousArbre, bool nomsSeulement)
        {
            try
            {
                using (RegistryKey r = RegistryKey.OpenBaseKey(ruche, RegistryView.Registry64))
                {
                    RegistryKey k = r.OpenSubKey(chemin, false);
                    if (k == null) return;
                    cles.Add(k);
                    sousArbres.Add(sousArbre);
                    filtres.Add(nomsSeulement ? Natif.REG_NOTIFY_CHANGE_NAME : Natif.REG_NOTIFY_CHANGE_NAME | Natif.REG_NOTIFY_CHANGE_LAST_SET);
                }
            }
            catch (Exception ex) { Log.Avert("Clé non observable " + chemin + " : " + ex.Message); }
        }

        public void Demarrer()
        {
            if (cles.Count == 0) return;
            var t = new Thread(Boucle);
            t.IsBackground = true;
            t.Name = "3esas-registre-" + nom;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        void Boucle()
        {
            var evts = new AutoResetEvent[cles.Count];
            try
            {
                var attente = new WaitHandle[cles.Count + 1];
                attente[0] = stop;
                for (int i = 0; i < cles.Count; i++)
                {
                    evts[i] = new AutoResetEvent(false);
                    Armer(i, evts[i]);
                    attente[i + 1] = evts[i];
                }
                while (true)
                {
                    int n = WaitHandle.WaitAny(attente);
                    if (n == 0) return;
                    Armer(n - 1, evts[n - 1]);
                    try { rappel(); }
                    catch (Exception ex) { Log.Erreur("Rappel du registre " + nom, ex); }
                }
            }
            catch (Exception ex) { Log.Erreur("Observateur du registre " + nom + " arrêté", ex); }
            finally
            {
                foreach (AutoResetEvent e in evts) if (e != null) e.Dispose();
                foreach (RegistryKey k in cles) k.Dispose();
            }
        }

        void Armer(int i, AutoResetEvent e)
        {
            int r = Natif.RegNotifyChangeKeyValue(cles[i].Handle, sousArbres[i], filtres[i], e.SafeWaitHandle, true);
            if (r != 0) Log.Avert("Surveillance du registre impossible (" + cles[i].Name + ", code " + r + ")");
        }

        public void Dispose() { stop.Set(); }
    }

    // ------------------------------------------------------------ Registre : Run, Winlogon, IFEO, AppInit_DLLs
    sealed class CapteurRegistre : CapteurBase
    {
        sealed class Cible
        {
            public RegistryHive Ruche;
            public string Chemin;
            public string[] Valeurs;   // null = toutes les valeurs
            public bool SousCles;      // lire la valeur dans chaque sous-cle (IFEO)
            public Cible(RegistryHive r, string c, string[] v, bool s) { Ruche = r; Chemin = c; Valeurs = v; SousCles = s; }
        }

        const string Cv = @"Software\Microsoft\Windows\CurrentVersion\";
        const string Cv32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\";
        const string Nt = @"Software\Microsoft\Windows NT\CurrentVersion\";
        const string Nt32 = @"Software\WOW6432Node\Microsoft\Windows NT\CurrentVersion\";

        static readonly Cible[] Cibles =
        {
            new Cible(RegistryHive.LocalMachine, Cv + "Run", null, false),
            new Cible(RegistryHive.LocalMachine, Cv + "RunOnce", null, false),
            new Cible(RegistryHive.LocalMachine, Cv32 + "Run", null, false),
            new Cible(RegistryHive.LocalMachine, Cv32 + "RunOnce", null, false),
            new Cible(RegistryHive.LocalMachine, Cv + @"Policies\Explorer\Run", null, false),
            new Cible(RegistryHive.CurrentUser, Cv + "Run", null, false),
            new Cible(RegistryHive.CurrentUser, Cv + "RunOnce", null, false),
            new Cible(RegistryHive.CurrentUser, Cv + @"Policies\Explorer\Run", null, false),
            new Cible(RegistryHive.LocalMachine, Nt + "Winlogon", new[] { "Shell", "Userinit" }, false),
            new Cible(RegistryHive.CurrentUser, Nt + "Winlogon", new[] { "Shell" }, false),
            new Cible(RegistryHive.LocalMachine, Nt + "Windows", new[] { "AppInit_DLLs", "LoadAppInit_DLLs" }, false),
            new Cible(RegistryHive.LocalMachine, Nt32 + "Windows", new[] { "AppInit_DLLs", "LoadAppInit_DLLs" }, false),
            new Cible(RegistryHive.LocalMachine, Nt + "Image File Execution Options", new[] { "Debugger" }, true),
            new Cible(RegistryHive.LocalMachine, Nt32 + "Image File Execution Options", new[] { "Debugger" }, true),
            new Cible(RegistryHive.LocalMachine, Nt + "SilentProcessExit", new[] { "MonitorProcess" }, true),
        };

        public override string Nom { get { return "Registre"; } }
        public override string Prefixe { get { return "reg"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            foreach (Cible c in Cibles)
            {
                string racine = (c.Ruche == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + c.Chemin;
                try
                {
                    using (RegistryKey h = Ruche(c.Ruche))
                    using (RegistryKey k = h.OpenSubKey(c.Chemin, false))
                    {
                        if (k == null) continue;
                        if (!c.SousCles) { LireValeurs(inst, k, racine, c.Valeurs); continue; }
                        foreach (string sous in k.GetSubKeyNames())
                        {
                            using (RegistryKey s = k.OpenSubKey(sous, false))
                                if (s != null) LireValeurs(inst, s, racine + "\\" + sous, c.Valeurs);
                        }
                    }
                }
                catch (Exception ex)
                {
                    inst.MarquerIncomplet(racine);
                    Log.Avert("Lecture impossible de " + racine + " : " + ex.Message);
                }
            }
            return inst;
        }

        static void LireValeurs(Instantane inst, RegistryKey k, string racine, string[] valeurs)
        {
            string[] noms = valeurs ?? k.GetValueNames();
            foreach (string n in noms)
            {
                object v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) continue;
                inst.Ajouter(racine + "|" + (n.Length == 0 ? "(défaut)" : n), TexteValeur(v));
            }
        }

        protected override void Observer()
        {
            var o = new ObservateurRegistre("persistance", Signaler);
            foreach (Cible c in Cibles) o.Ajouter(c.Ruche, c.Chemin, c.SousCles, false);
            o.Demarrer();
            ressources.Add(o);
        }
    }

    // ------------------------------------------------------------ Dossiers Demarrage
    sealed class CapteurDemarrage : CapteurBase
    {
        public override string Nom { get { return "Démarrage"; } }
        public override string Prefixe { get { return "demarrage"; } }

        static IEnumerable<KeyValuePair<string, string>> Dossiers()
        {
            yield return new KeyValuePair<string, string>("utilisateur", Environment.GetFolderPath(Environment.SpecialFolder.Startup));
            yield return new KeyValuePair<string, string>("commun", Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
        }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            foreach (var d in Dossiers())
            {
                if (string.IsNullOrEmpty(d.Value) || !Directory.Exists(d.Value)) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(d.Value))
                    {
                        string nom = Path.GetFileName(f);
                        if (string.Equals(nom, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            string valeur = Champs.Composer("sha256", Natif.Sha256Fichier(f));
                            if (nom.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                            {
                                string cible, args;
                                Raccourci.Lire(f, out cible, out args);
                                valeur = Champs.Composer("exec", cible, "args", args, "sha256", Natif.Sha256Fichier(f));
                            }
                            inst.Ajouter(d.Key + "|" + nom, valeur);
                        }
                        catch (Exception ex)
                        {
                            inst.MarquerIncomplet(d.Key + "|" + nom);
                            Log.Avert("Lecture impossible de " + f + " : " + ex.Message);
                        }
                    }
                }
                catch (Exception ex)
                {
                    inst.MarquerIncomplet(d.Key + "|");
                    Log.Avert("Dossier Démarrage illisible " + d.Value + " : " + ex.Message);
                }
            }
            return inst;
        }

        protected override void Observer()
        {
            foreach (var d in Dossiers()) ObserverDossier(d.Value, "*", false);
        }
    }

    static class Raccourci
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        }

        public static void Lire(string fichier, out string cible, out string arguments)
        {
            cible = ""; arguments = "";
            object o = null;
            try
            {
                o = new ShellLink();
                ((IPersistFile)o).Load(fichier, 0);
                var sl = (IShellLinkW)o;
                var sb = new StringBuilder(1024);
                sl.GetPath(sb, sb.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                cible = sb.ToString();
                sb = new StringBuilder(2048);
                sl.GetArguments(sb, sb.Capacity);
                arguments = sb.ToString();
            }
            catch (Exception ex) { Log.Avert("Raccourci illisible " + fichier + " : " + ex.Message); }
            finally { if (o != null) Marshal.ReleaseComObject(o); }
        }
    }

    // ------------------------------------------------------------ Taches planifiees (C:\Windows\System32\Tasks)
    sealed class CapteurTaches : CapteurBase
    {
        public static string Racine { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks"); } }

        public override string Nom { get { return "Tâches planifiées"; } }
        public override string Prefixe { get { return "tache"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            Parcourir(inst, Racine, "");
            return inst;
        }

        static void Parcourir(Instantane inst, string dossier, string relatif)
        {
            string[] fichiers, sous;
            try
            {
                fichiers = Directory.GetFiles(dossier);
                sous = Directory.GetDirectories(dossier);
            }
            catch (Exception ex)
            {
                inst.MarquerIncomplet(relatif + "\\");
                Log.Avert("Dossier de tâches illisible " + dossier + " : " + ex.Message);
                return;
            }
            foreach (string f in fichiers)
            {
                string cle = relatif + "\\" + Path.GetFileName(f);
                string v = LireTache(f);
                if (v == null) inst.MarquerIncomplet(cle);
                else inst.Ajouter(cle, v);
            }
            foreach (string s in sous) Parcourir(inst, s, relatif + "\\" + Path.GetFileName(s));
        }

        // Champs utiles d'une tache : etat, actions, niveau d'execution, compte. null si illisible.
        public static string LireTache(string fichier)
        {
            try
            {
                var doc = new XmlDocument();
                doc.XmlResolver = null;
                var reglages = new XmlReaderSettings();
                reglages.DtdProcessing = DtdProcessing.Prohibit;
                reglages.XmlResolver = null;
                using (var fs = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (XmlReader r = XmlReader.Create(fs, reglages))
                    doc.Load(r);
                var ns = new XmlNamespaceManager(doc.NameTable);
                ns.AddNamespace("t", "http://schemas.microsoft.com/windows/2004/02/mit/task");
                XmlNode en = doc.SelectSingleNode("/t:Task/t:Settings/t:Enabled", ns);
                bool actif = en == null || !string.Equals(en.InnerText.Trim(), "false", StringComparison.OrdinalIgnoreCase);
                var exec = new List<string>();
                var args = new List<string>();
                foreach (XmlNode x in doc.SelectNodes("/t:Task/t:Actions/t:Exec", ns))
                {
                    XmlNode c = x.SelectSingleNode("t:Command", ns);
                    XmlNode a = x.SelectSingleNode("t:Arguments", ns);
                    exec.Add(c != null ? c.InnerText.Trim() : "");
                    args.Add(a != null ? a.InnerText.Trim() : "");
                }
                var com = new List<string>();
                foreach (XmlNode x in doc.SelectNodes("/t:Task/t:Actions/t:ComHandler/t:ClassId", ns)) com.Add(x.InnerText.Trim());
                XmlNode niveau = doc.SelectSingleNode("/t:Task/t:Principals/t:Principal/t:RunLevel", ns);
                XmlNode compte = doc.SelectSingleNode("/t:Task/t:Principals/t:Principal/t:UserId", ns);
                return Champs.Composer(
                    "actif", actif ? "1" : "0",
                    "exec", string.Join(" && ", exec),
                    "args", string.Join(" && ", args),
                    "com", string.Join(" ", com),
                    "niveau", niveau != null ? niveau.InnerText.Trim() : "",
                    "compte", compte != null ? compte.InnerText.Trim() : "");
            }
            catch (Exception ex)
            {
                Log.Avert("Tâche illisible " + fichier + " : " + ex.Message);
                return null;
            }
        }

        protected override void Observer() { ObserverDossier(Racine, "*", true); }
    }

    // ------------------------------------------------------------ Services (registre HKLM\SYSTEM\CurrentControlSet\Services)
    sealed class CapteurServices : CapteurBase
    {
        const string Chemin = @"SYSTEM\CurrentControlSet\Services";

        public override string Nom { get { return "Services"; } }
        public override string Prefixe { get { return "svc"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            using (RegistryKey h = Ruche(RegistryHive.LocalMachine))
            using (RegistryKey svcs = h.OpenSubKey(Chemin, false))
            {
                if (svcs == null) { inst.Complet = false; return inst; }
                foreach (string nom in svcs.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey k = svcs.OpenSubKey(nom, false))
                        {
                            if (k == null) continue;
                            object t = k.GetValue("Type");
                            if (!(t is int)) continue;
                            int type = (int)t;
                            if ((type & 0x80) != 0) continue; // instances par session de services utilisateur (suffixe variable)
                            string dll = "";
                            using (RegistryKey p = k.OpenSubKey("Parameters", false))
                                if (p != null) dll = TexteValeur(p.GetValue("ServiceDll", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                            inst.Ajouter(nom, Champs.Composer(
                                "type", type.ToString(CultureInfo.InvariantCulture),
                                "start", TexteValeur(k.GetValue("Start")),
                                "image", TexteValeur(k.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames)),
                                "dll", dll,
                                "compte", TexteValeur(k.GetValue("ObjectName"))));
                        }
                    }
                    catch (Exception ex)
                    {
                        inst.MarquerIncomplet(nom);
                        Log.Avert("Service illisible " + nom + " : " + ex.Message);
                    }
                }
            }
            return inst;
        }

        protected override void Observer()
        {
            // Seulement l'apparition/disparition de sous-cles : le reste de l'arbre change trop souvent (bam, Tcpip...).
            var o = new ObservateurRegistre("services", Signaler);
            o.Ajouter(RegistryHive.LocalMachine, Chemin, false, true);
            o.Demarrer();
            ressources.Add(o);
        }
    }

    // ------------------------------------------------------------ Abonnements WMI permanents (root\subscription), lecture seule
    sealed class CapteurWmi : CapteurBase
    {
        public override string Nom { get { return "WMI"; } }
        public override string Prefixe { get { return "wmi"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            try
            {
                var scope = new ManagementScope(@"\\.\root\subscription");
                scope.Connect();
                foreach (ManagementObject o in Requete(scope, "SELECT * FROM __EventFilter"))
                    using (o) inst.Ajouter("__EventFilter|" + Prop(o, "Name"), Champs.Composer("requete", Prop(o, "Query"), "espace", Prop(o, "EventNamespace")));
                foreach (ManagementObject o in Requete(scope, "SELECT * FROM __EventConsumer"))
                    using (o)
                    {
                        string script = Prop(o, "ScriptText");
                        if (script.Length > 400) script = script.Substring(0, 400) + "…";
                        inst.Ajouter(o.ClassPath.ClassName + "|" + Prop(o, "Name"), Champs.Composer(
                            "commande", Prop(o, "CommandLineTemplate"), "exec", Prop(o, "ExecutablePath"),
                            "script", script, "fichier", Prop(o, "ScriptFileName")));
                    }
                foreach (ManagementObject o in Requete(scope, "SELECT * FROM __FilterToConsumerBinding"))
                    using (o) inst.Ajouter("__FilterToConsumerBinding|" + Prop(o, "Filter") + " -> " + Prop(o, "Consumer"), "lien");
            }
            catch (Exception ex)
            {
                inst.Complet = false;
                Log.Avert("WMI root\\subscription illisible : " + ex.Message);
            }
            return inst;
        }

        static ManagementObjectCollection Requete(ManagementScope scope, string q)
        {
            var opt = new EnumerationOptions();
            opt.Timeout = TimeSpan.FromSeconds(30);
            opt.ReturnImmediately = true;
            return new ManagementObjectSearcher(scope, new ObjectQuery(q), opt).Get();
        }

        static string Prop(ManagementBaseObject o, string nom)
        {
            try
            {
                object v = o[nom];
                return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            catch (ManagementException) { return ""; }
        }
    }

    // ------------------------------------------------------------ Auto-protection : tache "3esas" et fichiers installes
    sealed class CapteurSoiMeme : CapteurBase
    {
        public override string Nom { get { return "3esas"; } }
        public override string Prefixe { get { return "soi"; } }

        static string FichierTache { get { return Path.Combine(CapteurTaches.Racine, "3esas"); } }

        static string DossierInstallation
        {
            get
            {
                string d = Path.GetDirectoryName(EsasApp.CheminExe);
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                return d.StartsWith(pf, StringComparison.OrdinalIgnoreCase) ? d : null;
            }
        }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            if (File.Exists(FichierTache))
            {
                string v = CapteurTaches.LireTache(FichierTache);
                if (v == null) inst.MarquerIncomplet("tache");
                else inst.Ajouter("tache", v);
            }
            string dossier = DossierInstallation;
            if (dossier != null)
            {
                foreach (string f in Directory.GetFiles(dossier))
                {
                    try { inst.Ajouter("fichier|" + Path.GetFileName(f), Champs.Composer("sha256", Natif.Sha256Fichier(f))); }
                    catch (Exception ex) { inst.MarquerIncomplet("fichier|" + Path.GetFileName(f)); Log.Avert("Fichier de 3esas illisible : " + ex.Message); }
                }
            }
            return inst;
        }

        protected override void Observer()
        {
            ObserverDossier(CapteurTaches.Racine, "3esas", false);
            if (DossierInstallation != null) ObserverDossier(DossierInstallation, "*", false);
        }
    }
}
