// 3esas - capteurs systeme : fichiers, ports, DNS/proxy, comptes, protections, journaux d'evenements.
// Tous en lecture seule.
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml;
using Microsoft.Win32;

namespace Esas
{
    // ------------------------------------------------------------ Integrite de fichiers (SHA-256)
    sealed class CapteurFichiers : CapteurBase
    {
        const int MaxFichiers = 3000;
        const long TailleMaxHachage = 256L * 1024 * 1024;
        readonly Func<List<string>> chemins;
        readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public CapteurFichiers(Func<List<string>> chemins) { this.chemins = chemins; }

        public override string Nom { get { return "Fichiers"; } }
        public override string Prefixe { get { return "fichier"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            int n = 0;
            foreach (string brut in chemins())
            {
                string c = Environment.ExpandEnvironmentVariables(brut.Trim());
                if (c.Length == 0) continue;
                if (File.Exists(c)) Ajouter(inst, c);
                else if (Directory.Exists(c)) Parcourir(inst, c, ref n);
            }
            return inst;
        }

        void Parcourir(Instantane inst, string dossier, ref int n)
        {
            string[] fichiers, sous;
            try
            {
                fichiers = Directory.GetFiles(dossier);
                sous = Directory.GetDirectories(dossier);
            }
            catch (Exception ex)
            {
                inst.MarquerIncomplet(dossier.TrimEnd('\\') + "\\");
                Log.Avert("Dossier illisible " + dossier + " : " + ex.Message);
                return;
            }
            foreach (string f in fichiers)
            {
                if (++n > MaxFichiers)
                {
                    inst.MarquerIncomplet(dossier.TrimEnd('\\') + "\\");
                    return;
                }
                Ajouter(inst, f);
            }
            foreach (string s in sous) Parcourir(inst, s, ref n);
        }

        void Ajouter(Instantane inst, string f)
        {
            try
            {
                var fi = new FileInfo(f);
                string signature = fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                string empreinte;
                string enCache;
                if (cache.TryGetValue(f, out enCache) && enCache.StartsWith(signature + "|", StringComparison.Ordinal))
                    empreinte = enCache.Substring(signature.Length + 1);
                else
                {
                    empreinte = fi.Length > TailleMaxHachage ? "trop-gros-" + signature : Natif.Sha256Fichier(f);
                    cache[f] = signature + "|" + empreinte;
                }
                inst.Ajouter(f, Champs.Composer("sha256", empreinte, "taille", fi.Length.ToString(CultureInfo.InvariantCulture)));
            }
            catch (Exception ex)
            {
                inst.MarquerIncomplet(f);
                Log.Avert("Fichier illisible " + f + " : " + ex.Message);
            }
        }

        protected override void Observer()
        {
            foreach (string brut in chemins())
            {
                string c = Environment.ExpandEnvironmentVariables(brut.Trim());
                try
                {
                    if (Directory.Exists(c)) ObserverDossier(c, "*", true);
                    else if (File.Exists(c)) ObserverDossier(Path.GetDirectoryName(c), Path.GetFileName(c), false);
                }
                catch (Exception ex) { Log.Avert("Observation impossible de " + c + " : " + ex.Message); }
            }
        }

        public void Reconfigurer(Action<ICapteur> changement)
        {
            Arreter();
            Demarrer(changement);
        }
    }

    // ------------------------------------------------------------ Ports en ecoute (GetExtendedTcpTable / UdpTable)
    sealed class CapteurPorts : CapteurBase
    {
        const int AF_INET = 2, AF_INET6 = 23;
        const int TCP_TABLE_OWNER_PID_LISTENER = 3, UDP_TABLE_OWNER_PID = 1;

        public override string Nom { get { return "Ports"; } }
        public override string Prefixe { get { return "port"; } }
        public override int PeriodeSecondes { get { return 120; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            var valeurs = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
            var programmes = new Dictionary<int, string>();
            bool ok = Lire(true, AF_INET, valeurs, programmes) & Lire(true, AF_INET6, valeurs, programmes)
                    & Lire(false, AF_INET, valeurs, programmes) & Lire(false, AF_INET6, valeurs, programmes);
            if (!ok) inst.Complet = false;
            foreach (var kv in valeurs) inst.Ajouter(kv.Key, string.Join(",", kv.Value));
            return inst;
        }

        static bool Lire(bool tcp, int af, SortedDictionary<string, SortedSet<string>> valeurs, Dictionary<int, string> programmes)
        {
            int taille = 0;
            IntPtr buf = IntPtr.Zero;
            try
            {
                for (int essai = 0; essai < 4; essai++)
                {
                    int r = tcp ? Natif.GetExtendedTcpTable(buf, ref taille, false, af, TCP_TABLE_OWNER_PID_LISTENER, 0)
                                : Natif.GetExtendedUdpTable(buf, ref taille, false, af, UDP_TABLE_OWNER_PID, 0);
                    if (r == 0) break;
                    if (r != 122) { Log.Avert("Table des ports indisponible (code " + r + ")"); return false; }
                    if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                    taille += 4096;
                    buf = Marshal.AllocHGlobal(taille);
                    if (essai == 3) return false;
                }
                if (buf == IntPtr.Zero) return true;
                int n = Marshal.ReadInt32(buf);
                // MIB_TCPROW_OWNER_PID 24, MIB_TCP6ROW_OWNER_PID 56, MIB_UDPROW_OWNER_PID 12, MIB_UDP6ROW_OWNER_PID 28
                int tailleLigne = tcp ? (af == AF_INET ? 24 : 56) : (af == AF_INET ? 12 : 28);
                for (int i = 0; i < n; i++)
                {
                    IntPtr l = IntPtr.Add(buf, 4 + i * tailleLigne);
                    byte[] adr;
                    int portBrut, pid;
                    if (af == AF_INET)
                    {
                        int decalAdr = tcp ? 4 : 0;
                        adr = new byte[4];
                        Marshal.Copy(IntPtr.Add(l, decalAdr), adr, 0, 4);
                        portBrut = Marshal.ReadInt32(l, decalAdr + 4);
                        pid = Marshal.ReadInt32(l, tcp ? 20 : 8);
                    }
                    else
                    {
                        adr = new byte[16];
                        Marshal.Copy(l, adr, 0, 16);
                        portBrut = Marshal.ReadInt32(l, 20);
                        pid = Marshal.ReadInt32(l, tcp ? 52 : 24);
                    }
                    int port = ((portBrut & 0xFF) << 8) | ((portBrut >> 8) & 0xFF);
                    string prog;
                    if (!programmes.TryGetValue(pid, out prog))
                    {
                        prog = Natif.CheminProcessus(pid);
                        programmes[pid] = prog;
                    }
                    string cle = Reseau.SousClePort(tcp ? "tcp" : "udp", prog, port);
                    SortedSet<string> ens;
                    if (!valeurs.TryGetValue(cle, out ens)) { ens = new SortedSet<string>(StringComparer.Ordinal); valeurs[cle] = ens; }
                    ens.Add(Classer(new IPAddress(adr)));
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Erreur("Lecture des ports", ex);
                return false;
            }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
        }

        // Adresses stables : toutes, boucle locale, ou "interface" (adresse precise d'une carte, qui change avec le reseau).
        static string Classer(IPAddress a)
        {
            if (a.Equals(IPAddress.Any)) return "0.0.0.0";
            if (a.Equals(IPAddress.IPv6Any)) return "::";
            if (IPAddress.IsLoopback(a)) return a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "::1" : "127.0.0.1";
            return "interface";
        }
    }

    // ------------------------------------------------------------ DNS manuels et proxy systeme
    sealed class CapteurConfigReseau : CapteurBase
    {
        const string Tcpip = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
        const string Tcpip6 = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters";
        const string Internet = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

        public override string Nom { get { return "Réseau"; } }
        public override string Prefixe { get { return "net"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            using (RegistryKey hklm = Ruche(RegistryHive.LocalMachine))
            {
                LireDns(inst, hklm, Tcpip, "v4");
                LireDns(inst, hklm, Tcpip6, "v6");
                try
                {
                    using (RegistryKey k = hklm.OpenSubKey(Internet + @"\Connections", false))
                        inst.Ajouter("proxy|winhttp", Reseau.DecoderWinHttp(k == null ? null : k.GetValue("WinHttpSettings") as byte[]));
                }
                catch (Exception ex) { inst.MarquerIncomplet("proxy|winhttp"); Log.Avert("Proxy WinHTTP illisible : " + ex.Message); }
            }
            try
            {
                using (RegistryKey hkcu = Ruche(RegistryHive.CurrentUser))
                using (RegistryKey k = hkcu.OpenSubKey(Internet, false))
                {
                    if (k != null)
                        inst.Ajouter("proxy|utilisateur", Champs.Composer(
                            "actif", TexteValeur(k.GetValue("ProxyEnable")) == "1" ? "1" : "0",
                            "serveur", TexteValeur(k.GetValue("ProxyServer")),
                            "pac", TexteValeur(k.GetValue("AutoConfigURL"))));
                }
            }
            catch (Exception ex) { inst.MarquerIncomplet("proxy|utilisateur"); Log.Avert("Proxy utilisateur illisible : " + ex.Message); }
            return inst;
        }

        // Seuls les DNS saisis a la main (NameServer) comptent : ceux du DHCP changent avec chaque reseau.
        static void LireDns(Instantane inst, RegistryKey hklm, string chemin, string famille)
        {
            try
            {
                using (RegistryKey p = hklm.OpenSubKey(chemin, false))
                {
                    if (p == null) return;
                    string g = TexteValeur(p.GetValue("NameServer")).Trim();
                    if (g.Length > 0) inst.Ajouter("dns|" + famille + "|global", g);
                    using (RegistryKey ifs = p.OpenSubKey("Interfaces", false))
                    {
                        if (ifs == null) return;
                        foreach (string guid in ifs.GetSubKeyNames())
                            using (RegistryKey i = ifs.OpenSubKey(guid, false))
                            {
                                if (i == null) continue;
                                string s = TexteValeur(i.GetValue("NameServer")).Trim();
                                if (s.Length > 0) inst.Ajouter("dns|" + famille + "|" + guid, s);
                            }
                    }
                }
            }
            catch (Exception ex)
            {
                inst.MarquerIncomplet("dns|" + famille + "|");
                Log.Avert("DNS illisibles (" + famille + ") : " + ex.Message);
            }
        }

        protected override void Observer()
        {
            var o = new ObservateurRegistre("reseau", Signaler);
            o.Ajouter(RegistryHive.CurrentUser, Internet, false, false);
            o.Ajouter(RegistryHive.LocalMachine, Internet + @"\Connections", false, false);
            o.Ajouter(RegistryHive.LocalMachine, Tcpip + @"\Interfaces", true, false);
            o.Ajouter(RegistryHive.LocalMachine, Tcpip6 + @"\Interfaces", true, false);
            o.Demarrer();
            ressources.Add(o);
            NetworkAddressChangedEventHandler h = delegate { Signaler(); };
            NetworkChange.NetworkAddressChanged += h;
            ressources.Add(new Desabonnement(delegate { NetworkChange.NetworkAddressChanged -= h; }));
        }
    }

    sealed class Desabonnement : IDisposable
    {
        readonly Action action;
        public Desabonnement(Action a) { action = a; }
        public void Dispose() { action(); }
    }

    // ------------------------------------------------------------ Comptes locaux et groupe Administrateurs
    sealed class CapteurComptes : CapteurBase
    {
        public override string Nom { get { return "Comptes"; } }
        public override string Prefixe { get { return "cpt"; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            LireComptes(inst);
            LireAdministrateurs(inst);
            return inst;
        }

        static void LireComptes(Instantane inst)
        {
            IntPtr buf;
            int lus, total, reprise = 0;
            int r = Natif.NetUserEnum(null, 1, 2 /* FILTER_NORMAL_ACCOUNT */, out buf, -1, out lus, out total, ref reprise);
            try
            {
                if (r != 0) { inst.MarquerIncomplet("compte|"); Log.Avert("Liste des comptes indisponible (code " + r + ")"); return; }
                int taille = Marshal.SizeOf(typeof(Natif.USER_INFO_1));
                for (int i = 0; i < lus; i++)
                {
                    var u = (Natif.USER_INFO_1)Marshal.PtrToStructure(IntPtr.Add(buf, i * taille), typeof(Natif.USER_INFO_1));
                    inst.Ajouter("compte|" + u.name, Champs.Composer("actif", (u.flags & 2) == 0 ? "1" : "0"));
                }
            }
            finally { if (buf != IntPtr.Zero) Natif.NetApiBufferFree(buf); }
        }

        static void LireAdministrateurs(Instantane inst)
        {
            string groupe;
            try
            {
                string nt = new SecurityIdentifier(ReglesEvenements.SidAdministrateurs).Translate(typeof(NTAccount)).Value;
                groupe = nt.Substring(nt.IndexOf('\\') + 1);
            }
            catch (Exception ex) { inst.MarquerIncomplet("admin|"); Log.Avert("Groupe Administrateurs introuvable : " + ex.Message); return; }
            IntPtr buf;
            int lus, total;
            int r = Natif.NetLocalGroupGetMembers(null, groupe, 2, out buf, -1, out lus, out total, IntPtr.Zero);
            try
            {
                if (r != 0) { inst.MarquerIncomplet("admin|"); Log.Avert("Membres des Administrateurs indisponibles (code " + r + ")"); return; }
                int taille = Marshal.SizeOf(typeof(Natif.LOCALGROUP_MEMBERS_INFO_2));
                for (int i = 0; i < lus; i++)
                {
                    var m = (Natif.LOCALGROUP_MEMBERS_INFO_2)Marshal.PtrToStructure(IntPtr.Add(buf, i * taille), typeof(Natif.LOCALGROUP_MEMBERS_INFO_2));
                    string sid = new SecurityIdentifier(m.sid).Value;
                    inst.Ajouter("admin|" + sid, m.domainAndName ?? sid);
                }
            }
            finally { if (buf != IntPtr.Zero) Natif.NetApiBufferFree(buf); }
        }
    }

    // ------------------------------------------------------------ Pare-feu, antivirus (Centre de securite), exclusions Defender
    sealed class CapteurProtections : CapteurBase
    {
        const string Politique = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";
        const string Gpo = @"SOFTWARE\Policies\Microsoft\WindowsFirewall";
        const string Exclusions = @"SOFTWARE\Microsoft\Windows Defender\Exclusions";

        public override string Nom { get { return "Protections"; } }
        public override string Prefixe { get { return "prot"; } }
        public override int PeriodeSecondes { get { return 300; } }

        public override Instantane Capturer()
        {
            var inst = new Instantane(Prefixe);
            string[,] profils = { { "DomainProfile", "DomainProfile", "Domaine" }, { "StandardProfile", "PrivateProfile", "Privé" }, { "PublicProfile", "PublicProfile", "Public" } };
            using (RegistryKey hklm = Ruche(RegistryHive.LocalMachine))
            {
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        string v = null;
                        using (RegistryKey g = hklm.OpenSubKey(Gpo + "\\" + profils[i, 1], false))
                            if (g != null && g.GetValue("EnableFirewall") != null) v = TexteValeur(g.GetValue("EnableFirewall"));
                        if (v == null)
                            using (RegistryKey k = hklm.OpenSubKey(Politique + "\\" + profils[i, 0], false))
                                if (k != null) v = TexteValeur(k.GetValue("EnableFirewall"));
                        if (v != null) inst.Ajouter("parefeu|" + profils[i, 2], v == "0" ? "0" : "1");
                    }
                    catch (Exception ex) { inst.MarquerIncomplet("parefeu|" + profils[i, 2]); Log.Avert("Pare-feu illisible : " + ex.Message); }
                }
                foreach (string type in new[] { "Paths", "Processes", "Extensions", "IpAddresses" })
                {
                    try
                    {
                        using (RegistryKey k = hklm.OpenSubKey(Exclusions + "\\" + type, false))
                            if (k != null)
                                foreach (string n in k.GetValueNames()) inst.Ajouter("exclusion|" + type + "|" + n, TexteValeur(k.GetValue(n)));
                    }
                    catch (Exception) { inst.MarquerIncomplet("exclusion|" + type + "|"); }
                }
            }
            try
            {
                var opt = new EnumerationOptions();
                opt.Timeout = TimeSpan.FromSeconds(30);
                var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\SecurityCenter2"),
                    new ObjectQuery("SELECT displayName, productState FROM AntiVirusProduct"), opt);
                foreach (ManagementObject o in s.Get())
                    using (o)
                    {
                        string nom = Convert.ToString(o["displayName"], CultureInfo.InvariantCulture);
                        int etat = Convert.ToInt32(o["productState"], CultureInfo.InvariantCulture);
                        bool actif, aJour;
                        Reseau.DecoderEtatAntivirus(etat, out actif, out aJour);
                        inst.Ajouter("av|" + nom, Champs.Composer("actif", actif ? "1" : "0", "ajour", aJour ? "1" : "0"));
                    }
            }
            catch (Exception ex) { inst.MarquerIncomplet("av|"); Log.Avert("Centre de sécurité illisible : " + ex.Message); }
            return inst;
        }

        protected override void Observer()
        {
            var o = new ObservateurRegistre("protections", Signaler);
            foreach (string p in new[] { "DomainProfile", "StandardProfile", "PublicProfile" })
                o.Ajouter(RegistryHive.LocalMachine, Politique + "\\" + p, false, false);
            o.Ajouter(RegistryHive.LocalMachine, Exclusions, true, false);
            o.Demarrer();
            ressources.Add(o);
        }

        public void Declencher() { Signaler(); }
    }

    // ------------------------------------------------------------ Journaux d'evenements (EventLogWatcher, temps reel)
    sealed class SurveillanceJournaux : IDisposable
    {
        public const string JournalPareFeu = "Microsoft-Windows-Windows Firewall With Advanced Security/Firewall";
        readonly List<EventLogWatcher> observateurs = new List<EventLogWatcher>();
        public event Action<EvenementJournal> Evenement;
        public readonly List<string> Indisponibles = new List<string>();

        public void Demarrer(Func<string, long> signet)
        {
            Ajouter(ReglesEvenements.JournalSecurite, new[] { 4720, 4732, 4728, 4756, 4625, 4698, 1102 }, signet);
            Ajouter(ReglesEvenements.JournalSysteme, new[] { 7045, 104 }, signet);
            Ajouter(ReglesEvenements.JournalDefender, new[] { 5001, 5010, 5012, 1116, 1117, 5007 }, signet);
            Ajouter(JournalPareFeu, new[] { 2003 }, signet);
        }

        void Ajouter(string journal, int[] ids, Func<string, long> signet)
        {
            try
            {
                var termes = new List<string>();
                foreach (int i in ids) termes.Add("EventID=" + i.ToString(CultureInfo.InvariantCulture));
                long dernier = signet(journal);
                string xpath = "*[System[(" + string.Join(" or ", termes) + ")" +
                               (dernier > 0 ? " and (EventRecordID > " + dernier.ToString(CultureInfo.InvariantCulture) + ")" : "") + "]]";
                var w = new EventLogWatcher(new EventLogQuery(journal, PathType.LogName, xpath), null, dernier > 0);
                w.EventRecordWritten += delegate (object s, EventRecordWrittenEventArgs e) { Traiter(journal, e); };
                w.Enabled = true;
                observateurs.Add(w);
                Log.Info("Journal surveillé : " + journal + (dernier > 0 ? " (reprise après l'enregistrement " + dernier + ")" : ""));
            }
            catch (Exception ex)
            {
                Indisponibles.Add(journal);
                Log.Avert("Journal inaccessible " + journal + " : " + ex.Message);
            }
        }

        void Traiter(string journal, EventRecordWrittenEventArgs e)
        {
            try
            {
                if (e.EventException != null) { Log.Erreur("Lecture du journal " + journal, e.EventException); return; }
                if (e.EventRecord == null) return;
                using (EventRecord r = e.EventRecord)
                {
                    var ev = new EvenementJournal();
                    ev.Journal = journal;
                    ev.Id = r.Id;
                    ev.Date = r.TimeCreated.HasValue ? new DateTimeOffset(r.TimeCreated.Value) : DateTimeOffset.Now;
                    ev.Numero = r.RecordId ?? 0;
                    LireDonnees(r.ToXml(), ev);
                    Action<EvenementJournal> h = Evenement;
                    if (h != null) h(ev);
                }
            }
            catch (Exception ex) { Log.Erreur("Traitement d'un événement de " + journal, ex); }
        }

        // EventData/Data[@Name] ou UserData/*/* : on garde nom -> texte.
        static void LireDonnees(string xml, EvenementJournal ev)
        {
            var doc = new XmlDocument();
            doc.XmlResolver = null;
            doc.LoadXml(xml);
            foreach (XmlNode n in doc.DocumentElement.ChildNodes)
            {
                if (n.LocalName == "EventData")
                {
                    foreach (XmlNode d in n.ChildNodes)
                    {
                        XmlAttribute a = d.Attributes == null ? null : d.Attributes["Name"];
                        if (a != null) ev.Donnees[a.Value] = d.InnerText;
                    }
                }
                else if (n.LocalName == "UserData")
                {
                    foreach (XmlNode bloc in n.ChildNodes)
                        foreach (XmlNode d in bloc.ChildNodes)
                            if (d.NodeType == XmlNodeType.Element) ev.Donnees[d.LocalName] = d.InnerText;
                }
            }
        }

        public void Dispose()
        {
            foreach (EventLogWatcher w in observateurs) { try { w.Enabled = false; w.Dispose(); } catch { } }
            observateurs.Clear();
        }
    }
}
