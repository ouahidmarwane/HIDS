// 3esas - point d'entree, journal de fonctionnement, stockage, coffre (cle HMAC), instance unique, appels natifs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Esas
{
    static class EsasApp
    {
        public const string Version = "1.0.0";

        [STAThread]
        static int Main(string[] args)
        {
            Stockage stockage;
            try { stockage = new Stockage(); }
            catch { return 2; }
            Log.Initialiser(stockage.Dossier);
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                Log.Erreur("Plantage non intercepté (arrêt du programme : " + (e.IsTerminating ? "oui" : "non") + ")", e.ExceptionObject as Exception);
            };

            foreach (string a in args)
                if (string.Equals(a, "--diagnostic", StringComparison.OrdinalIgnoreCase))
                    return Diagnostic.Executer(stockage);

            Log.Info("Démarrage de 3esas " + Version + " (" + (EstAdministrateur() ? "administrateur" : "utilisateur standard, surveillance partielle") + ")");
            var instance = new InstanceUnique();
            if (!instance.Acquerir())
            {
                Log.Info("Une autre instance de 3esas répond : celle-ci s'arrête.");
                return 0;
            }
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception ex) { Log.Erreur("Priorité basse impossible", ex); }

            var app = new System.Windows.Application();
            app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += delegate (object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                Log.Erreur("Erreur dans l'interface", e.Exception);
                e.Handled = true;
            };

            var moteur = new Moteur(stockage);
            var icone = new IconeBarre(moteur, app);
            instance.DemandeAffichage += delegate
            {
                app.Dispatcher.BeginInvoke(new Action(delegate
                {
                    instance.Repondre();
                    icone.OuvrirFenetre();
                }));
            };
            moteur.Demarrer();
            app.Run();
            moteur.Arreter();
            icone.Dispose();
            instance.Liberer();
            Log.Info("Arrêt de 3esas.");
            return 0;
        }

        public static bool EstAdministrateur()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static string CheminExe
        {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
        }
    }

    // ------------------------------------------------------------ Journal de fonctionnement
    static class Log
    {
        static readonly object verrou = new object();
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        static string chemin;

        public static void Initialiser(string dossier) { chemin = Path.Combine(dossier, "3esas.log"); }

        public static void Info(string m) { Ecrire("INFO  ", m); }
        public static void Avert(string m) { Ecrire("AVERT ", m); }

        public static void Erreur(string m, Exception ex)
        {
            Ecrire("ERREUR", ex == null ? m : m + " : " + ex);
        }

        static void Ecrire(string niveau, string m)
        {
            if (chemin == null) return;
            try
            {
                lock (verrou)
                {
                    var fi = new FileInfo(chemin);
                    if (fi.Exists && fi.Length > 5 * 1024 * 1024)
                    {
                        string ancien = Path.Combine(fi.DirectoryName, "3esas.1.log");
                        if (File.Exists(ancien)) File.Delete(ancien);
                        File.Move(chemin, ancien);
                    }
                    File.AppendAllText(chemin, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + niveau + "] [T" +
                        Thread.CurrentThread.ManagedThreadId + "] " + m + Environment.NewLine, Utf8);
                }
            }
            catch { }
        }
    }

    // ------------------------------------------------------------ Fichiers de donnees (%LOCALAPPDATA%\3esas)
    sealed class Stockage
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        readonly object verrouAlertes = new object();
        public readonly string Dossier;

        public Stockage()
        {
            Dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3esas");
            Directory.CreateDirectory(Dossier);
        }

        public string FichierReference { get { return Path.Combine(Dossier, "reference.json"); } }
        public string FichierAlertes { get { return Path.Combine(Dossier, "alertes.jsonl"); } }
        public string FichierReglages { get { return Path.Combine(Dossier, "reglages.json"); } }
        public string FichierEtat { get { return Path.Combine(Dossier, "etat.json"); } }
        public string FichierDiagnostic { get { return Path.Combine(Dossier, "diagnostic.txt"); } }

        public string Lire(string chemin)
        {
            if (!File.Exists(chemin)) return null;
            using (var fs = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Utf8, true))
                return r.ReadToEnd();
        }

        public void EcrireAtomique(string chemin, string texte)
        {
            string tmp = chemin + ".tmp";
            File.WriteAllText(tmp, texte, Utf8);
            if (File.Exists(chemin))
            {
                try { File.Replace(tmp, chemin, null, true); return; }
                catch (IOException) { File.Delete(chemin); }
                catch (UnauthorizedAccessException) { File.Delete(chemin); }
            }
            File.Move(tmp, chemin);
        }

        public void AjouterAlerte(string ligne)
        {
            lock (verrouAlertes)
            {
                var fi = new FileInfo(FichierAlertes);
                if (fi.Exists && fi.Length > 10 * 1024 * 1024)
                    File.Move(FichierAlertes, Path.Combine(Dossier, "alertes-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jsonl"));
                byte[] b = Utf8.GetBytes(ligne + "\n");
                using (var fs = new FileStream(FichierAlertes, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    fs.Write(b, 0, b.Length);
            }
        }

        public List<string> LireLignesAlertes(int maximum)
        {
            var l = new List<string>();
            string texte = Lire(FichierAlertes);
            if (texte == null) return l;
            l.AddRange(texte.Split('\n'));
            if (l.Count > maximum) l.RemoveRange(0, l.Count - maximum);
            return l;
        }
    }

    // ------------------------------------------------------------ Cle HMAC protegee par DPAPI dans HKCU
    static class Coffre
    {
        const string Chemin = @"Software\3esas";
        static readonly byte[] Entropie = Encoding.UTF8.GetBytes("3esas-reference-v1");

        public static byte[] Obtenir(out bool creee)
        {
            creee = false;
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Chemin))
            {
                var protegee = k.GetValue("Cle") as byte[];
                if (protegee != null)
                {
                    try { return ProtectedData.Unprotect(protegee, Entropie, DataProtectionScope.CurrentUser); }
                    catch (CryptographicException ex) { Log.Erreur("Clé HMAC illisible : une nouvelle clé est créée", ex); }
                }
                byte[] cle = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(cle);
                k.SetValue("Cle", ProtectedData.Protect(cle, Entropie, DataProtectionScope.CurrentUser), RegistryValueKind.Binary);
                creee = true;
                return cle;
            }
        }
    }

    // ------------------------------------------------------------ Instance unique (mutex Global\3esas) et prise de relais
    sealed class InstanceUnique
    {
        Mutex mutex;
        EventWaitHandle ping, pong;
        bool possede;
        public event Action DemandeAffichage;

        public bool Acquerir()
        {
            string prefixe = @"Global\";
            bool cree;
            try { mutex = CreerMutex(prefixe + "3esas", out cree); }
            catch (UnauthorizedAccessException)
            {
                // Sans privilege SeCreateGlobalPrivilege (utilisateur standard) ou objet cree par une instance elevee.
                prefixe = @"Local\";
                try { mutex = CreerMutex(prefixe + "3esas", out cree); }
                catch (UnauthorizedAccessException) { return false; }
            }
            ping = CreerEvenement(prefixe + "3esas-ping");
            pong = CreerEvenement(prefixe + "3esas-pong");
            possede = cree;
            if (!possede)
            {
                try { possede = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { possede = true; }
            }
            if (!possede)
            {
                if (ping == null || pong == null) return false;
                pong.Reset();
                ping.Set();
                if (pong.WaitOne(10000)) return false;
                Log.Avert("L'instance précédente ne répond pas depuis 10 s : prise de relais.");
                ArreterAncienne();
                try { possede = mutex.WaitOne(15000); }
                catch (AbandonedMutexException) { possede = true; }
                if (!possede)
                {
                    Log.Erreur("Impossible de prendre le relais de l'instance bloquée.", null);
                    return false;
                }
                ping.Reset();
            }
            if (ping != null)
            {
                var veille = new Thread(Veiller);
                veille.IsBackground = true;
                veille.Name = "3esas-instance";
                veille.Start();
            }
            return true;
        }

        void Veiller()
        {
            while (true)
            {
                try
                {
                    ping.WaitOne();
                    Action h = DemandeAffichage;
                    if (h != null) h();
                }
                catch (Exception ex)
                {
                    Log.Erreur("Veille d'instance", ex);
                    Thread.Sleep(5000);
                }
            }
        }

        public void Repondre()
        {
            try { if (pong != null) pong.Set(); } catch { }
        }

        static Mutex CreerMutex(string nom, out bool cree)
        {
            var sec = new MutexSecurity();
            sec.AddAccessRule(new MutexAccessRule(WindowsIdentity.GetCurrent().User, MutexRights.FullControl, AccessControlType.Allow));
            return new Mutex(true, nom, out cree, sec);
        }

        static EventWaitHandle CreerEvenement(string nom)
        {
            try
            {
                var sec = new EventWaitHandleSecurity();
                sec.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                bool cree;
                return new EventWaitHandle(false, EventResetMode.AutoReset, nom, out cree, sec);
            }
            catch (Exception ex)
            {
                Log.Erreur("Événement " + nom + " indisponible", ex);
                return null;
            }
        }

        // Termine uniquement un 3esas.exe situe au meme chemin que celui-ci.
        static void ArreterAncienne()
        {
            int moi = Process.GetCurrentProcess().Id;
            string monChemin = EsasApp.CheminExe;
            foreach (Process p in Process.GetProcessesByName("3esas"))
            {
                try
                {
                    if (p.Id == moi) continue;
                    if (!string.Equals(Natif.CheminProcessus(p.Id), monChemin, StringComparison.OrdinalIgnoreCase)) continue;
                    Log.Avert("Arrêt de l'instance bloquée (PID " + p.Id + ").");
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception ex) { Log.Erreur("Arrêt de l'ancienne instance impossible", ex); }
                finally { p.Dispose(); }
            }
        }

        public void Liberer()
        {
            try { if (possede) mutex.ReleaseMutex(); } catch { }
        }
    }

    // ------------------------------------------------------------ Appels natifs (lecture seule)
    static class Natif
    {
        public const int REG_NOTIFY_CHANGE_NAME = 0x1;
        public const int REG_NOTIFY_CHANGE_LAST_SET = 0x4;
        const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("advapi32.dll")]
        public static extern int RegNotifyChangeKeyValue(SafeRegistryHandle hKey, bool bWatchSubtree, int dwNotifyFilter, SafeWaitHandle hEvent, bool fAsynchronous);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr h);

        [DllImport("iphlpapi.dll")]
        public static extern int GetExtendedTcpTable(IntPtr pTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, int reserved);

        [DllImport("iphlpapi.dll")]
        public static extern int GetExtendedUdpTable(IntPtr pTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, int reserved);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserEnum(string serverName, int level, int filter, out IntPtr bufPtr, int prefMaxLen,
                                             out int entriesRead, out int totalEntries, ref int resumeHandle);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupGetMembers(string serverName, string groupName, int level, out IntPtr bufPtr,
                                                         int prefMaxLen, out int entriesRead, out int totalEntries, IntPtr resumeHandle);

        [DllImport("netapi32.dll")]
        public static extern int NetApiBufferFree(IntPtr buffer);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct USER_INFO_1
        {
            public string name;
            public string password;
            public int passwordAge;
            public int priv;
            public string homeDir;
            public string comment;
            public int flags;
            public string scriptPath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct LOCALGROUP_MEMBERS_INFO_2
        {
            public IntPtr sid;
            public int sidUsage;
            public string domainAndName;
        }

        // Chemin de l'executable d'un processus sans lire sa memoire (PROCESS_QUERY_LIMITED_INFORMATION).
        public static string CheminProcessus(int pid)
        {
            if (pid == 0) return "inactif";
            if (pid == 4) return "system";
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int taille = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref taille) ? sb.ToString(0, taille) : "";
            }
            finally { CloseHandle(h); }
        }

        public static string Sha256Fichier(string chemin)
        {
            using (var fs = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new StringBuilder(64);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
