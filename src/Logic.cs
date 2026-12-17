// LOGIC-BEGIN
// 3esas - Logic : aucune dependance a Windows.
// Compilable seule avec csc (C# 5, .NET 4.8) ou mcs (Mono) : voir tests\lancer_tests.bat
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Esas
{
    public enum Gravite { Info = 0, Attention = 1, Critique = 2 }
    public enum TypeEcart { Ajout, Suppression, Modification }

    public static class Statuts
    {
        public const string Nouvelle = "nouvelle";
        public const string Autorisee = "autorisee";
        public const string Gardee = "gardee";
    }

    public static class Noms
    {
        public static string DeGravite(Gravite g)
        {
            switch (g)
            {
                case Gravite.Critique: return "Critique";
                case Gravite.Attention: return "Attention";
                default: return "Info";
            }
        }

        public static Gravite VersGravite(string s)
        {
            if (string.Equals(s, "Critique", StringComparison.OrdinalIgnoreCase)) return Gravite.Critique;
            if (string.Equals(s, "Attention", StringComparison.OrdinalIgnoreCase)) return Gravite.Attention;
            return Gravite.Info;
        }

        public static string Date(DateTimeOffset d)
        {
            return d.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        public static DateTimeOffset LireDate(string s, DateTimeOffset defaut)
        {
            DateTimeOffset d;
            if (!string.IsNullOrEmpty(s) && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            return defaut;
        }

        public static string DernierSegment(string chemin)
        {
            if (string.IsNullOrEmpty(chemin)) return "";
            string c = chemin.TrimEnd('\\', '/');
            int i = c.LastIndexOfAny(new[] { '\\', '/' });
            return i >= 0 ? c.Substring(i + 1) : c;
        }
    }

    // ------------------------------------------------------------------ JSON
    public sealed class ObjetJson : List<KeyValuePair<string, object>>
    {
        public ObjetJson Ajouter(string cle, object valeur)
        {
            Add(new KeyValuePair<string, object>(cle, valeur));
            return this;
        }
    }

    public static class Json
    {
        public static string Ecrire(object valeur)
        {
            var sb = new StringBuilder();
            Valeur(sb, valeur);
            return sb.ToString();
        }

        static void Valeur(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            string s = v as string;
            if (s != null) { Chaine(sb, s); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long || v is short || v is byte || v is uint)
            {
                sb.Append(Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (v is double || v is float || v is decimal)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            var ord = v as IList<KeyValuePair<string, object>>;
            if (ord != null)
            {
                sb.Append('{');
                for (int i = 0; i < ord.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Chaine(sb, ord[i].Key); sb.Append(':'); Valeur(sb, ord[i].Value);
                }
                sb.Append('}');
                return;
            }
            var ds = v as IDictionary<string, string>;
            if (ds != null)
            {
                sb.Append('{');
                bool premier = true;
                foreach (var kv in ds)
                {
                    if (!premier) sb.Append(',');
                    premier = false;
                    Chaine(sb, kv.Key); sb.Append(':'); Valeur(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            var dobj = v as IDictionary<string, object>;
            if (dobj != null)
            {
                sb.Append('{');
                bool premier = true;
                foreach (var kv in dobj)
                {
                    if (!premier) sb.Append(',');
                    premier = false;
                    Chaine(sb, kv.Key); sb.Append(':'); Valeur(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            var en = v as IEnumerable;
            if (en != null)
            {
                sb.Append('[');
                bool premier = true;
                foreach (object o in en)
                {
                    if (!premier) sb.Append(',');
                    premier = false;
                    Valeur(sb, o);
                }
                sb.Append(']');
                return;
            }
            Chaine(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        public static void Chaine(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static object Lire(string texte)
        {
            if (texte == null) throw new FormatException("JSON : texte vide");
            var a = new Analyseur(texte);
            a.Blancs();
            object v = a.Valeur(0);
            a.Blancs();
            if (a.Pos != texte.Length) throw new FormatException("JSON : caractères en trop (position " + a.Pos + ")");
            return v;
        }

        public static string Texte(IDictionary<string, object> d, string cle)
        {
            object v;
            if (d != null && d.TryGetValue(cle, out v) && v != null)
                return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
            return null;
        }

        public static long Entier(IDictionary<string, object> d, string cle, long defaut)
        {
            object v;
            if (d != null && d.TryGetValue(cle, out v) && v != null)
            {
                if (v is long) return (long)v;
                if (v is double) return (long)(double)v;
                long r;
                if (v is string && long.TryParse((string)v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r)) return r;
            }
            return defaut;
        }

        public static bool Booleen(IDictionary<string, object> d, string cle, bool defaut)
        {
            object v;
            if (d != null && d.TryGetValue(cle, out v) && v is bool) return (bool)v;
            return defaut;
        }

        sealed class Analyseur
        {
            readonly string t;
            public int Pos;

            public Analyseur(string texte)
            {
                t = texte;
                if (t.Length > 0 && t[0] == '\uFEFF') Pos = 1;
            }

            FormatException Erreur(string m) { return new FormatException("JSON : " + m + " (position " + Pos + ")"); }

            public void Blancs()
            {
                while (Pos < t.Length && (t[Pos] == ' ' || t[Pos] == '\t' || t[Pos] == '\n' || t[Pos] == '\r')) Pos++;
            }

            char Car()
            {
                if (Pos >= t.Length) throw Erreur("fin inattendue");
                return t[Pos];
            }

            public object Valeur(int profondeur)
            {
                if (profondeur > 64) throw Erreur("imbrication trop profonde");
                Blancs();
                char c = Car();
                if (c == '{') return Objet(profondeur);
                if (c == '[') return Tableau(profondeur);
                if (c == '"') return Chaine();
                if (c == 't') { Mot("true"); return true; }
                if (c == 'f') { Mot("false"); return false; }
                if (c == 'n') { Mot("null"); return null; }
                if (c == '-' || (c >= '0' && c <= '9')) return Nombre();
                throw Erreur("caractère inattendu '" + c + "'");
            }

            void Mot(string m)
            {
                if (Pos + m.Length > t.Length || string.CompareOrdinal(t, Pos, m, 0, m.Length) != 0) throw Erreur("'" + m + "' attendu");
                Pos += m.Length;
            }

            Dictionary<string, object> Objet(int profondeur)
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                Pos++;
                Blancs();
                if (Car() == '}') { Pos++; return d; }
                while (true)
                {
                    Blancs();
                    if (Car() != '"') throw Erreur("clé attendue");
                    string k = Chaine();
                    Blancs();
                    if (Car() != ':') throw Erreur("':' attendu");
                    Pos++;
                    d[k] = Valeur(profondeur + 1);
                    Blancs();
                    char c = Car();
                    Pos++;
                    if (c == ',') continue;
                    if (c == '}') return d;
                    throw Erreur("',' ou '}' attendu");
                }
            }

            List<object> Tableau(int profondeur)
            {
                var l = new List<object>();
                Pos++;
                Blancs();
                if (Car() == ']') { Pos++; return l; }
                while (true)
                {
                    l.Add(Valeur(profondeur + 1));
                    Blancs();
                    char c = Car();
                    Pos++;
                    if (c == ',') continue;
                    if (c == ']') return l;
                    throw Erreur("',' ou ']' attendu");
                }
            }

            string Chaine()
            {
                Pos++;
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Car();
                    Pos++;
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        char e = Car();
                        Pos++;
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                int code;
                                if (Pos + 4 > t.Length || !int.TryParse(t.Substring(Pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                                    throw Erreur("séquence \\u invalide");
                                sb.Append((char)code);
                                Pos += 4;
                                break;
                            default: throw Erreur("échappement invalide");
                        }
                    }
                    else if (c < 0x20) throw Erreur("caractère de contrôle dans une chaîne");
                    else sb.Append(c);
                }
            }

            object Nombre()
            {
                int debut = Pos;
                if (t[Pos] == '-') Pos++;
                while (Pos < t.Length && "0123456789+-.eE".IndexOf(t[Pos]) >= 0) Pos++;
                string s = t.Substring(debut, Pos - debut);
                long l;
                if (long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
                double d;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                throw Erreur("nombre invalide");
            }
        }
    }

    // ------------------------------------------------------------ Champs "cle=valeur" (une par ligne)
    public static class Champs
    {
        public static string Composer(params string[] paires)
        {
            var sb = new StringBuilder();
            for (int i = 0; i + 1 < paires.Length; i += 2)
            {
                if (sb.Length > 0) sb.Append('\n');
                string v = paires[i + 1] ?? "";
                sb.Append(paires[i]).Append('=').Append(v.Replace("\r", " ").Replace("\n", " "));
            }
            return sb.ToString();
        }

        public static Dictionary<string, string> Lire(string valeur)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(valeur)) return d;
            foreach (string l in valeur.Split('\n'))
            {
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1);
            }
            return d;
        }

        public static string Valeur(string valeur, string cle)
        {
            string r;
            return Lire(valeur).TryGetValue(cle, out r) ? r : "";
        }
    }

    // ------------------------------------------------------------ Chemins et commandes
    public static class Chemins
    {
        static readonly string[] DossiersSuspects =
        {
            "\\temp\\", "\\tmp\\", "\\downloads\\", "\\users\\public\\", "\\$recycle.bin\\",
            "\\perflogs\\", "%temp%", "%tmp%", "\\windows\\tasks\\", "\\spool\\drivers\\color\\"
        };

        static readonly Regex RacineAppData = new Regex(
            @"\\appdata\\(roaming|local|locallow)\\[^\\""]+\.(exe|dll|bat|cmd|vbs|vbe|js|jse|wsf|ps1|scr|hta|com|pif)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex SegmentVersion = new Regex(
            @"\\(app-)?[0-9]+(\.[0-9]+){1,3}(?=\\|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Une commande ou un chemin a l'allure d'un logiciel malveillant.
        public static bool Suspect(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            // Les valeurs composees "exec=...\nargs=..." sont aplaties pour reperer " -enc" etc.
            string s = " " + v.ToLowerInvariant().Replace('\n', ' ').Replace('=', ' ') + " ";
            foreach (string d in DossiersSuspects) if (s.Contains(d)) return true;
            if (RacineAppData.IsMatch(s)) return true;
            if (s.Contains("http://") || s.Contains("https://")) return true;
            bool ps = s.Contains("powershell") || s.Contains("pwsh");
            if (ps && (s.Contains(" -enc") || s.Contains(" -e ") || s.Contains(" -ec ") || s.Contains("frombase64string")
                       || s.Contains("downloadstring") || s.Contains("downloadfile") || s.Contains("invoke-expression")
                       || s.Contains("iex ") || s.Contains("iex(") || s.Contains("hidden")))
                return true;
            if (s.Contains("mshta") || s.Contains("javascript:") || s.Contains("vbscript:") || s.Contains("scrobj.dll")) return true;
            if (s.Contains("certutil") && (s.Contains("urlcache") || s.Contains("-decode"))) return true;
            if (s.Contains("bitsadmin") && s.Contains("/transfer")) return true;
            if (s.Contains("wscript") || s.Contains("cscript")) return true;
            return false;
        }

        public static bool EmplacementSysteme(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            string s = v.ToLowerInvariant().Trim('"', ' ');
            return s.Contains(":\\windows\\") || s.StartsWith("%systemroot%") || s.StartsWith("%windir%")
                || s.Contains(":\\program files") || s.StartsWith("%programfiles") || s.StartsWith("system32\\")
                || s.StartsWith("\\systemroot\\") || s.StartsWith("%programfiles(x86)%");
        }

        public static string ExtraireExecutable(string commande)
        {
            if (string.IsNullOrEmpty(commande)) return "";
            string s = commande.Trim();
            if (s.StartsWith("\""))
            {
                int f = s.IndexOf('"', 1);
                return f > 0 ? s.Substring(1, f - 1) : s.Substring(1);
            }
            int i = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i >= 0) return s.Substring(0, i + 4);
            int sp = s.IndexOf(' ');
            return sp > 0 ? s.Substring(0, sp) : s;
        }

        // Remplace les dossiers de version (app-1.0.9, 120.0.2210.91) par * pour garder une cle stable.
        public static string Normaliser(string chemin)
        {
            if (string.IsNullOrEmpty(chemin)) return "";
            return SegmentVersion.Replace(chemin.ToLowerInvariant(), "\\*");
        }

        public static bool EstBoucleLocale(string adresses)
        {
            if (string.IsNullOrEmpty(adresses)) return false;
            foreach (string brut in adresses.Split(','))
            {
                string a = brut.Trim();
                if (a.Length == 0) continue;
                if (a != "::1" && !a.StartsWith("127.")) return false;
            }
            return adresses.Trim().Length > 0;
        }
    }

    public static class Reseau
    {
        public static string SousClePort(string proto, string programme, int port)
        {
            string p = Chemins.Normaliser(string.IsNullOrEmpty(programme) ? "inconnu" : programme);
            if (proto.ToLowerInvariant().StartsWith("udp")) return "udp|" + p;
            return "tcp|" + p + "|" + (port >= 49152 ? "dyn" : port.ToString(CultureInfo.InvariantCulture));
        }

        // Valeur binaire WinHttpSettings : [taille][compteur][drapeaux][lg proxy][proxy][lg exceptions][exceptions]
        public static string DecoderWinHttp(byte[] b)
        {
            if (b == null || b.Length < 12) return "direct";
            int drapeaux = BitConverter.ToInt32(b, 8);
            if ((drapeaux & 2) == 0) return "direct";
            int pos = 12;
            string proxy = LireAscii(b, ref pos);
            if (proxy == null) return "inconnu";
            string exceptions = LireAscii(b, ref pos);
            return "proxy=" + proxy + (string.IsNullOrEmpty(exceptions) ? "" : " exceptions=" + exceptions);
        }

        static string LireAscii(byte[] b, ref int pos)
        {
            if (pos + 4 > b.Length) return null;
            int n = BitConverter.ToInt32(b, pos);
            pos += 4;
            if (n < 0 || pos + n > b.Length) return null;
            string s = Encoding.ASCII.GetString(b, pos, n);
            pos += n;
            return s;
        }

        // productState du Centre de securite : octet du milieu = etat, octet bas = signatures.
        public static void DecoderEtatAntivirus(int etat, out bool actif, out bool aJour)
        {
            int produit = (etat >> 8) & 0xFF;
            int signatures = etat & 0xFF;
            actif = (produit & 0x10) != 0;
            aJour = signatures == 0;
        }
    }

    // ------------------------------------------------------------ Signature
    public static class Signature
    {
        public static string Calculer(byte[] cle, string texte)
        {
            using (var h = new HMACSHA256(cle))
                return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(texte ?? "")));
        }

        public static bool Verifier(byte[] cle, string texte, string attendu)
        {
            if (attendu == null) return false;
            string calcule = Calculer(cle, texte);
            if (calcule.Length != attendu.Length) return false;
            int diff = 0;
            for (int i = 0; i < calcule.Length; i++) diff |= calcule[i] ^ attendu[i];
            return diff == 0;
        }

        public static string Sha256Hex(byte[] donnees)
        {
            using (var s = SHA256.Create())
            {
                byte[] h = s.ComputeHash(donnees);
                var sb = new StringBuilder(64);
                foreach (byte x in h) sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }

    // ------------------------------------------------------------ Instantanes et ecarts
    public sealed class Instantane
    {
        public readonly string Prefixe;
        public readonly Dictionary<string, string> Elements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool Complet = true;
        public readonly List<string> ZonesIncompletes = new List<string>();

        public Instantane(string prefixe) { Prefixe = prefixe; }

        public void Ajouter(string sousCle, string valeur) { Elements[Prefixe + "|" + sousCle] = valeur ?? ""; }

        public void MarquerIncomplet(string sousPrefixe) { ZonesIncompletes.Add(Prefixe + "|" + sousPrefixe); }

        public bool SuppressionFiable(string cle)
        {
            if (!Complet) return false;
            foreach (string z in ZonesIncompletes)
                if (cle.StartsWith(z, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
    }

    public sealed class Ecart
    {
        public TypeEcart Type;
        public string Cle;
        public string Avant;
        public string Apres;

        public Ecart(TypeEcart type, string cle, string avant, string apres)
        {
            Type = type; Cle = cle; Avant = avant; Apres = apres;
        }
    }

    public static class Comparateur
    {
        public static List<Ecart> Comparer(IDictionary<string, string> reference, Instantane inst)
        {
            string p = inst.Prefixe + "|";
            var res = new List<Ecart>();
            foreach (var kv in reference)
            {
                if (!kv.Key.StartsWith(p, StringComparison.OrdinalIgnoreCase)) continue;
                string v;
                if (!inst.Elements.TryGetValue(kv.Key, out v))
                {
                    if (inst.SuppressionFiable(kv.Key)) res.Add(new Ecart(TypeEcart.Suppression, kv.Key, kv.Value, null));
                }
                else if (!string.Equals(v, kv.Value, StringComparison.Ordinal))
                    res.Add(new Ecart(TypeEcart.Modification, kv.Key, kv.Value, v));
            }
            foreach (var kv in inst.Elements)
                if (!reference.ContainsKey(kv.Key)) res.Add(new Ecart(TypeEcart.Ajout, kv.Key, null, kv.Value));
            res.Sort(delegate (Ecart a, Ecart b) { return string.CompareOrdinal(a.Cle, b.Cle); });
            return res;
        }
    }

    // ------------------------------------------------------------ Reference signee
    public sealed class Reference
    {
        public DateTimeOffset Creee;
        public DateTimeOffset ApprentissageJusqua;
        public readonly SortedDictionary<string, string> Elements = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly SortedDictionary<string, string> Regles = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static Reference Nouvelle(DateTimeOffset maintenant, int heuresApprentissage)
        {
            var r = new Reference();
            r.Creee = maintenant;
            r.ApprentissageJusqua = maintenant.AddHours(heuresApprentissage);
            return r;
        }

        public bool EnApprentissage(DateTimeOffset maintenant) { return maintenant < ApprentissageJusqua; }

        public string Canonique()
        {
            return Json.Ecrire(new ObjetJson()
                .Ajouter("version", 1)
                .Ajouter("creee", Noms.Date(Creee))
                .Ajouter("apprentissageJusqua", Noms.Date(ApprentissageJusqua))
                .Ajouter("elements", Elements)
                .Ajouter("regles", Regles));
        }

        public string Serialiser(byte[] cle)
        {
            string c = Canonique();
            return "{\"contenu\":" + c + ",\"hmac\":\"" + Signature.Calculer(cle, c) + "\"}";
        }

        public static Reference Charger(string texte, byte[] cle, out bool signatureValide)
        {
            var racine = Json.Lire(texte) as IDictionary<string, object>;
            if (racine == null) throw new FormatException("Référence : objet JSON attendu");
            object c;
            if (!racine.TryGetValue("contenu", out c) || !(c is IDictionary<string, object>))
                throw new FormatException("Référence : champ 'contenu' manquant");
            var d = (IDictionary<string, object>)c;
            var r = new Reference();
            r.Creee = Noms.LireDate(Json.Texte(d, "creee"), DateTimeOffset.MinValue);
            r.ApprentissageJusqua = Noms.LireDate(Json.Texte(d, "apprentissageJusqua"), DateTimeOffset.MinValue);
            Remplir(d, "elements", r.Elements);
            Remplir(d, "regles", r.Regles);
            string h = Json.Texte(racine, "hmac");
            signatureValide = h != null && Signature.Verifier(cle, r.Canonique(), h);
            return r;
        }

        static void Remplir(IDictionary<string, object> d, string nom, IDictionary<string, string> cible)
        {
            object o;
            if (!d.TryGetValue(nom, out o)) return;
            var src = o as IDictionary<string, object>;
            if (src == null) return;
            foreach (var kv in src) cible[kv.Key] = kv.Value as string ?? "";
        }

        public void Appliquer(Ecart e)
        {
            if (e.Type == TypeEcart.Suppression) Elements.Remove(e.Cle);
            else Elements[e.Cle] = e.Apres ?? "";
        }

        public void AjouterRegle(string signature, DateTimeOffset depuis) { Regles[signature] = Noms.Date(depuis); }

        public bool EstAutorise(string signature) { return signature != null && Regles.ContainsKey(signature); }
    }

    // ------------------------------------------------------------ Alertes
    public sealed class Alerte
    {
        public string Id = NouvelId();
        public DateTimeOffset Date;
        public Gravite Gravite;
        public string Categorie = "";
        public string Capteur = "";
        public string Titre = "";
        public string Objet = "";
        public string Avant;
        public string Apres;
        public string Cause = "";
        public string Cle = "";
        public string Statut = Statuts.Nouvelle;

        public static string NouvelId() { return Guid.NewGuid().ToString("N").Substring(0, 16); }

        // Ecart de reference (vs evenement de journal, dont la cle commence par evt|).
        public bool EstEcart { get { return Cle != null && !Cle.StartsWith("evt|", StringComparison.Ordinal); } }

        public string CleDedup { get { return (Cle ?? "") + "\u001f" + (Apres ?? "\u2205"); } }

        public ObjetJson VersJson()
        {
            return new ObjetJson()
                .Ajouter("type", "alerte").Ajouter("id", Id).Ajouter("date", Noms.Date(Date))
                .Ajouter("gravite", Noms.DeGravite(Gravite)).Ajouter("categorie", Categorie)
                .Ajouter("capteur", Capteur).Ajouter("titre", Titre).Ajouter("objet", Objet)
                .Ajouter("avant", Avant).Ajouter("apres", Apres).Ajouter("cause", Cause).Ajouter("cle", Cle);
        }

        public static Alerte DepuisJson(IDictionary<string, object> d)
        {
            string id = Json.Texte(d, "id");
            if (string.IsNullOrEmpty(id)) return null;
            var a = new Alerte();
            a.Id = id;
            a.Date = Noms.LireDate(Json.Texte(d, "date"), DateTimeOffset.MinValue);
            a.Gravite = Noms.VersGravite(Json.Texte(d, "gravite"));
            a.Categorie = Json.Texte(d, "categorie") ?? "";
            a.Capteur = Json.Texte(d, "capteur") ?? "";
            a.Titre = Json.Texte(d, "titre") ?? "";
            a.Objet = Json.Texte(d, "objet") ?? "";
            a.Avant = Json.Texte(d, "avant");
            a.Apres = Json.Texte(d, "apres");
            a.Cause = Json.Texte(d, "cause") ?? "";
            a.Cle = Json.Texte(d, "cle") ?? "";
            return a;
        }
    }

    public static class Jsonl
    {
        public static string LigneAlerte(Alerte a) { return Json.Ecrire(a.VersJson()); }

        public static string LigneDecision(string id, string decision, DateTimeOffset date)
        {
            return Json.Ecrire(new ObjetJson().Ajouter("type", "decision").Ajouter("id", id)
                .Ajouter("date", Noms.Date(date)).Ajouter("decision", decision));
        }

        public static List<Alerte> Fusionner(IEnumerable<string> lignes, out int erreurs)
        {
            erreurs = 0;
            var parId = new Dictionary<string, Alerte>(StringComparer.Ordinal);
            var ordre = new List<Alerte>();
            foreach (string l in lignes)
            {
                if (string.IsNullOrWhiteSpace(l)) continue;
                IDictionary<string, object> d;
                try { d = Json.Lire(l) as IDictionary<string, object>; }
                catch (FormatException) { erreurs++; continue; }
                if (d == null) { erreurs++; continue; }
                string type = Json.Texte(d, "type");
                if (type == "alerte")
                {
                    Alerte a = Alerte.DepuisJson(d);
                    if (a == null) { erreurs++; continue; }
                    if (!parId.ContainsKey(a.Id)) { parId[a.Id] = a; ordre.Add(a); }
                }
                else if (type == "decision")
                {
                    string id = Json.Texte(d, "id");
                    string dec = Json.Texte(d, "decision");
                    Alerte a;
                    if (id != null && dec != null && parId.TryGetValue(id, out a)) a.Statut = dec;
                }
                else erreurs++;
            }
            return ordre;
        }
    }

    public static class Csv
    {
        public const string Entete = "Date;Gravité;Catégorie;Capteur;Titre;Objet;Avant;Après;Cause;Statut";

        public static string Champ(string s)
        {
            if (s == null) return "";
            if (s.Length > 0 && "=+-@".IndexOf(s[0]) >= 0) s = "'" + s;
            if (s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static string Ligne(Alerte a)
        {
            return string.Join(";", new[]
            {
                Champ(Noms.Date(a.Date)), Champ(Noms.DeGravite(a.Gravite)), Champ(a.Categorie), Champ(a.Capteur),
                Champ(a.Titre), Champ(a.Objet), Champ(a.Avant), Champ(a.Apres), Champ(a.Cause), Champ(a.Statut)
            });
        }
    }
}
// LOGIC-END
