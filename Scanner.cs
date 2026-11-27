using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace AltScan
{
    // ===================== Skaner =====================
    static class Scanner
    {
        public static readonly string[] StageLabels = new string[]
        {
            "Reading launchers and alt managers", "Reading logs and process memory",
            "Reading Discord data", "Asking Mojang for UUIDs", "Comparing with computer history", "Checking USN Journal and bypass traces"
        };

        static readonly Regex NickRe = new Regex(@"^[A-Za-z0-9_]{3,16}\z", RegexOptions.Compiled);
        static readonly Regex UuidRe = new Regex(
            @"^[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}\z", RegexOptions.Compiled);
        static readonly Regex LogUserRe = new Regex(@"Setting user: ([A-Za-z0-9_]{3,16})", RegexOptions.Compiled);
        static readonly Regex SkipKeys = new Regex("token|secret|password|key|auth|session|xuid|email|mail",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex DiscordIdRe = new Regex("user_id_cache.{0,16}?\"?(\\d{17,20})",
            RegexOptions.Singleline | RegexOptions.Compiled);

        static readonly HashSet<string> NameKeys = new HashSet<string> { "name", "username", "displayname", "gamertag", "playername" };
        static readonly HashSet<string> UuidKeys = new HashSet<string> { "id", "uuid", "uniqueid" };

        static readonly string[] UsnKeywords = new string[]
        {
            ".minecraft", "launcher_accounts", "launcher_profiles", "usercache", "usernamecache", "latest.log", "lunar", "badlion",
            "feather", "prism", "multimc", "polymc", "modrinth", "curseforge", "atlauncher", "sklauncher", "tlauncher", "technic",
            "gdlauncher", "labymod", "essential", "microsoft_accounts", "accounts.json", "accounts.nbt", "alts.json", "alts.txt",
            "meteor", "wurst", "aristois", "liquidbounce", "impact", "vape", "rusherhack",
            "discord", "vesktop", "leveldb", "msadres", "javaw.exe-", "java.exe-", "minecraft"
        };

        // pliki, ktorych skasowanie/zmiana nazwy jest szczegolnie podejrzana (listy kont)
        static readonly string[] UsnStrong = new string[]
        {
            "launcher_accounts", "launcher_profiles", "accounts.json", "accounts.nbt", "alts.json", "alts.txt", "usercache",
            "usernamecache", "microsoft_accounts", "tlauncherprofiles", "msadres", "latest.log", ".pf"
        };

        public static bool IsNick(string s) { return NickRe.IsMatch(s); }
        public static string AppData() { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); }
        public static string Home() { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }

        public static JavaScriptSerializer Json()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 200;
            return s;
        }

        static string NormUuid(string u) { return u.Replace("-", "").ToLowerInvariant(); }

        public static string ReadTextShared(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        // ---- dopasowanie "rozmyte" (odpowiednik difflib.SequenceMatcher.ratio) ----
        static string Normalize(string nick)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in nick.ToLowerInvariant())
            {
                switch (ch)
                {
                    case '0': sb.Append('o'); break;
                    case '1': sb.Append('i'); break;
                    case '3': sb.Append('e'); break;
                    case '4': sb.Append('a'); break;
                    case '5': sb.Append('s'); break;
                    case '7': sb.Append('t'); break;
                    case '9': sb.Append('g'); break;
                    case 'l': sb.Append('i'); break;
                    case '@': sb.Append('a'); break;
                    case '$': sb.Append('s'); break;
                    case '_': break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        static int MatchCount(string a, int alo, int ahi, string b, int blo, int bhi)
        {
            int best = 0, bi = 0, bj = 0;
            for (int i = alo; i < ahi; i++)
            {
                for (int j = blo; j < bhi; j++)
                {
                    int k = 0;
                    while (i + k < ahi && j + k < bhi && a[i + k] == b[j + k]) k++;
                    if (k > best) { best = k; bi = i; bj = j; }
                }
            }
            if (best == 0) return 0;
            return best + MatchCount(a, alo, bi, b, blo, bj) + MatchCount(a, bi + best, ahi, b, bj + best, bhi);
        }

        static string TrimDigits(string a)
        {
            int n = a.Length;
            while (n > 0 && char.IsDigit(a[n - 1])) n--;
            return a.Substring(0, n);
        }

        static int Levenshtein(string a, string b)
        {
            int[] prev = new int[b.Length + 1], cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                int[] t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }

        static int CommonPrefix(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length), i = 0;
            while (i < n && a[i] == b[i]) i++;
            return i;
        }

        // Podobienstwo dwoch nickow 0..1: wielkosc liter, "_", cyfry zamiast liter (leet), cyfry na koncu,
        // zawieranie, dystans edycyjny, wspolny poczatek i klasyczny wspolczynnik ciaglych fragmentow.
        public static double MatchScore(string target, string cand)
        {
            if (string.Equals(target, cand, StringComparison.OrdinalIgnoreCase)) return 1.0;
            string a = Normalize(target), b = Normalize(cand);
            if (a.Length == 0 || b.Length == 0) return 0;
            if (a == b) return 0.97;
            string ta = TrimDigits(a), tb = TrimDigits(b);
            if (ta.Length >= 4 && ta == tb) return 0.92;
            int mn = Math.Min(a.Length, b.Length), mx = Math.Max(a.Length, b.Length);
            double best = 2.0 * MatchCount(a, 0, a.Length, b, 0, b.Length) / (a.Length + b.Length);
            if (mn >= 3 && (a.Contains(b) || b.Contains(a))) best = Math.Max(best, 0.75 + 0.15 * mn / mx);
            if (mx >= 5) best = Math.Max(best, 1.0 - (double)Levenshtein(a, b) / mx);
            int pre = CommonPrefix(a, b);
            if (pre >= 5 && pre >= mn * 0.7) best = Math.Max(best, 0.85);
            return best;
        }

        public static bool FuzzyMatch(string target, string cand)
        {
            return MatchScore(target, cand) >= 0.75;
        }

        // ---- pliki launcherów ----
        static void AddCand(List<string[]> l, string name, string path) { l.Add(new string[] { name, path }); }

        static List<string[]> CandidateFiles()
        {
            string ap = AppData(), home = Home();
            string mc = Path.Combine(ap, ".minecraft");
            List<string[]> l = new List<string[]>();
            AddCand(l, "Minecraft (official launcher)", Path.Combine(mc, "launcher_accounts.json"));
            AddCand(l, "Minecraft (official launcher)", Path.Combine(mc, "launcher_profiles.json"));
            AddCand(l, "Minecraft (usercache)", Path.Combine(mc, "usercache.json"));
            AddCand(l, "Lunar Client", Path.Combine(home, ".lunarclient", "settings", "game", "accounts.json"));
            AddCand(l, "Prism Launcher", Path.Combine(ap, "PrismLauncher", "accounts.json"));
            AddCand(l, "PolyMC", Path.Combine(ap, "PolyMC", "accounts.json"));
            AddCand(l, "MultiMC", Path.Combine(ap, "MultiMC", "accounts.json"));
            AddCand(l, "Feather", Path.Combine(ap, ".feather", "accounts.json"));
            AddCand(l, "ATLauncher", Path.Combine(ap, "ATLauncher", "accounts.json"));
            AddCand(l, "ATLauncher", Path.Combine(home, "ATLauncher", "accounts.json"));
            AddCand(l, "SKLauncher", Path.Combine(mc, "skl_accounts.json"));
            AddCand(l, "Badlion Client", Path.Combine(mc, "badlion_accounts.json"));
            AddCand(l, "Technic Launcher", Path.Combine(ap, ".technic", "launcher.json"));
            AddCand(l, "Minecraft (usercache)", Path.Combine(mc, "usernamecache.json"));
            AddCand(l, "TLauncher", Path.Combine(mc, "TlauncherProfiles.json"));
            AddCand(l, "TLauncher", Path.Combine(mc, "tlauncher_profiles.json"));
            return l;
        }

        public static void Walk(object obj, HashSet<string> names, HashSet<string> uuids, List<string[]> pairs)
        {
            IDictionary<string, object> d = obj as IDictionary<string, object>;
            if (d != null)
            {
                string pairName = null, pairUuid = null;
                foreach (KeyValuePair<string, object> kv in d)
                {
                    if (SkipKeys.IsMatch(kv.Key)) continue;
                    string kl = kv.Key.ToLowerInvariant();
                    string s = kv.Value as string;
                    if (s != null)
                    {
                        if (NameKeys.Contains(kl) && NickRe.IsMatch(s)) { names.Add(s); if (pairName == null) pairName = s; }
                        else if (UuidKeys.Contains(kl) && UuidRe.IsMatch(s)) { string nu = NormUuid(s); uuids.Add(nu); if (pairUuid == null) pairUuid = nu; }
                    }
                    else
                    {
                        Walk(kv.Value, names, uuids, pairs);
                    }
                }
                if (pairName != null && pairUuid != null) pairs.Add(new string[] { pairName, pairUuid });
                return;
            }
            System.Collections.IEnumerable list = obj as System.Collections.IEnumerable;
            if (list != null && !(obj is string))
            {
                foreach (object item in list) Walk(item, names, uuids, pairs);
            }
        }

        static List<LauncherHit> ScanJsonFiles()
        {
            List<LauncherHit> results = new List<LauncherHit>();
            foreach (string[] c in CandidateFiles())
            {
                if (!File.Exists(c[1])) continue;
                try
                {
                    object data = Json().DeserializeObject(ReadTextShared(c[1]));
                    LauncherHit h = new LauncherHit();
                    h.Launcher = c[0];
                    h.Path = c[1];
                    h.IsCache = c[0] == "Minecraft (usercache)";
                    object root = data;
                    if (c[1].EndsWith("launcher_profiles.json", StringComparison.OrdinalIgnoreCase))
                    {
                        IDictionary<string, object> dd = data as IDictionary<string, object>;
                        object adb;
                        root = (dd != null && dd.TryGetValue("authenticationDatabase", out adb)) ? adb : null;
                    }
                    Walk(root, h.Names, h.Uuids, h.Pairs);
                    if (h.Names.Count > 0 || h.Uuids.Count > 0) results.Add(h);
                }
                catch (Exception) { }
            }
            return results;
        }

        // ---- logi gry, logi launcherow, crash-reporty ----
        class LogPattern
        {
            public string Hint, Tag;
            public Regex Re;
        }

        static LogPattern LP(string hint, string tag, string regex)
        {
            return new LogPattern { Hint = hint, Tag = tag, Re = new Regex(regex, RegexOptions.Compiled) };
        }

        static readonly LogPattern[] LogPatterns = new LogPattern[]
        {
            LP("Setting user: ", "", @"Setting user: ([A-Za-z0-9_]{3,16})(?![A-Za-z0-9_])"),
            LP("--username", "", @"--username(?:\s+|=)""?([A-Za-z0-9_]{3,16})(?![A-Za-z0-9_])"),
            LP("[LC Accounts] Loaded content for [", "Lunar", @"\[LC Accounts\] Loaded content for \[([A-Za-z0-9_]{3,16})\]"),
            LP("Adding session: ", "Badlion", @"Adding session: ([A-Za-z0-9_]{3,16})(?![A-Za-z0-9_])"),
            LP("\"mcUsername\"", "Feather", "\"mcUsername\"\\s*:\\s*\"([A-Za-z0-9_]{3,16})\""),
            LP("['", "crash report", @"(?:LocalPlayer|EntityPlayerSP|ClientPlayerEntity)\['([A-Za-z0-9_]{3,16})'")
        };

        static void AddLogRoot(List<string[]> roots, HashSet<string> seen, string label, string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            string key = dir.TrimEnd('\\').ToLowerInvariant();
            if (seen.Add(key)) roots.Add(new string[] { label, dir });
        }

        static List<string[]> LogRoots(List<string> extraGameDirs)
        {
            string ap = AppData(), home = Home();
            string mc = Path.Combine(ap, ".minecraft");
            List<string[]> roots = new List<string[]>();
            HashSet<string> seen = new HashSet<string>();
            AddLogRoot(roots, seen, "Minecraft", Path.Combine(mc, "logs"));
            AddLogRoot(roots, seen, "Minecraft", Path.Combine(mc, "crash-reports"));
            AddLogRoot(roots, seen, "Lunar Client", Path.Combine(home, ".lunarclient", "logs"));
            AddLogRoot(roots, seen, "Feather", Path.Combine(ap, ".feather", "logs"));
            AddLogRoot(roots, seen, "TLauncher", Path.Combine(ap, ".tlauncher"));
            AddLogRoot(roots, seen, "Prism", Path.Combine(ap, "PrismLauncher", "logs"));
            AddLogRoot(roots, seen, "PolyMC", Path.Combine(ap, "PolyMC", "logs"));
            AddLogRoot(roots, seen, "MultiMC", Path.Combine(ap, "MultiMC", "logs"));
            AddLogRoot(roots, seen, "ATLauncher", Path.Combine(ap, "ATLauncher", "logs"));

            // Lunar: kazda wersja ma wlasny folder logs (offline\<wersja>\logs, offline\multiver\logs)
            string lo = Path.Combine(home, ".lunarclient", "offline");
            if (Directory.Exists(lo))
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(lo))
                        AddLogRoot(roots, seen, "Lunar Client", Path.Combine(d, "logs"));
                }
                catch (Exception) { }
            }

            // Gra uruchomiona teraz moze miec niestandardowy folder (--gameDir)
            if (extraGameDirs != null)
            {
                foreach (string g in extraGameDirs)
                {
                    AddLogRoot(roots, seen, "Minecraft (running)", Path.Combine(g, "logs"));
                    AddLogRoot(roots, seen, "Minecraft (running)", Path.Combine(g, "crash-reports"));
                }
            }

            List<string[]> parents = new List<string[]>();
            parents.Add(new string[] { "Prism", Path.Combine(ap, "PrismLauncher", "instances") });
            parents.Add(new string[] { "PolyMC", Path.Combine(ap, "PolyMC", "instances") });
            parents.Add(new string[] { "MultiMC", Path.Combine(ap, "MultiMC", "instances") });
            parents.Add(new string[] { "Modrinth", Path.Combine(ap, "ModrinthApp", "profiles") });
            parents.Add(new string[] { "CurseForge", Path.Combine(home, "curseforge", "minecraft", "Instances") });
            parents.Add(new string[] { "ATLauncher", Path.Combine(ap, "ATLauncher", "instances") });
            parents.Add(new string[] { "ATLauncher", Path.Combine(home, "ATLauncher", "instances") });
            parents.Add(new string[] { "Technic", Path.Combine(ap, ".technic", "modpacks") });
            parents.Add(new string[] { "Feather", Path.Combine(ap, ".feather", "instances") });
            parents.Add(new string[] { "GDLauncher", Path.Combine(ap, "gdlauncher_next", "instances") });
            parents.Add(new string[] { "GDLauncher", Path.Combine(ap, "gdlauncher_carbon", "data", "instances") });
            foreach (string[] p in parents)
            {
                if (!Directory.Exists(p[1])) continue;
                try
                {
                    foreach (string inst in Directory.GetDirectories(p[1]))
                    {
                        string instName = Path.GetFileName(inst);
                        string[] subs = new string[] { "logs", "crash-reports", Path.Combine(".minecraft", "logs"), Path.Combine(".minecraft", "crash-reports"),
                            Path.Combine("minecraft", "logs"), Path.Combine("minecraft", "crash-reports") };
                        foreach (string sub in subs)
                        {
                            string full = Path.Combine(inst, sub);
                            if (Directory.Exists(full)) AddLogRoot(roots, seen, p[0] + "/" + instName, full);
                        }
                    }
                }
                catch (Exception) { }
            }
            return roots;
        }

        static void EnumLogFiles(string dir, int depth, List<string> files)
        {
            if (files.Count > 8000) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir)) files.Add(f);
                if (depth <= 0) return;
                foreach (string d in Directory.GetDirectories(dir)) EnumLogFiles(d, depth - 1, files);
            }
            catch (Exception) { }
        }

        static void ScanLogFile(string path, string label, Dictionary<string, HashSet<string>> found)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool crash = path.IndexOf("crash-reports", StringComparison.OrdinalIgnoreCase) >= 0;
            if (ext != ".gz" && ext != ".log" && !(ext == ".txt" && crash)) return;
            try
            {
                if (new FileInfo(path).Length > 256L * 1024 * 1024) return;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    Stream s = fs;
                    if (ext == ".gz") s = new GZipStream(fs, CompressionMode.Decompress);
                    using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (line.Length < 8 || line.Length > 4000) continue;
                            foreach (LogPattern lp in LogPatterns)
                            {
                                if (line.IndexOf(lp.Hint, StringComparison.Ordinal) < 0) continue;
                                Match m = lp.Re.Match(line);
                                if (!m.Success) continue;
                                string nick = m.Groups[1].Value;
                                HashSet<string> set;
                                if (!found.TryGetValue(nick, out set))
                                {
                                    set = new HashSet<string>();
                                    found[nick] = set;
                                }
                                set.Add(lp.Tag.Length > 0 ? label + " (" + lp.Tag + ")" : label);
                            }
                        }
                    }
                }
            }
            catch (Exception) { }
        }

        static Dictionary<string, HashSet<string>> ScanLogs(List<string> extraGameDirs)
        {
            Dictionary<string, HashSet<string>> found = new Dictionary<string, HashSet<string>>();
            foreach (string[] root in LogRoots(extraGameDirs))
            {
                if (!Directory.Exists(root[1])) continue;
                List<string> files = new List<string>();
                EnumLogFiles(root[1], 3, files);
                foreach (string f in files) ScanLogFile(f, root[0], found);
            }
            return found;
        }

        // ---- Discord: konta (ID + nazwa) z danych aplikacji, klientow i przegladarek ----
        // Czyta tylko numer ID i nazwe uzytkownika. Tokenow, maili i hasel nie bierze.
        class DiscordHit { public string Id, Username = "", Avatar = ""; public List<string> Labels = new List<string>(); }

        static readonly Regex DiscordJsonIdRe = new Regex("\"id\"\\s*:\\s*\"(\\d{17,20})\"", RegexOptions.Compiled);
        static readonly Regex DiscordUserNameRe = new Regex("\"username\"\\s*:\\s*\"([^\"\\\\]{1,64})\"", RegexOptions.Compiled);

        static readonly Regex DiscordAvatarRe = new Regex("\"avatar\"\\s*:\\s*\"([A-Za-z0-9_]{16,40})\"", RegexOptions.Compiled);

        static void AddDiscord(Dictionary<string, DiscordHit> map, List<DiscordHit> order, string label, string id, string username, string avatar)
        {
            DiscordHit h;
            if (!map.TryGetValue(id, out h))
            {
                h = new DiscordHit { Id = id };
                map[id] = h;
                order.Add(h);
            }
            if (!h.Labels.Contains(label)) h.Labels.Add(label);
            if (string.IsNullOrEmpty(h.Username) && !string.IsNullOrEmpty(username)) h.Username = username;
            if (string.IsNullOrEmpty(h.Avatar) && !string.IsNullOrEmpty(avatar)) h.Avatar = avatar;
        }

        // Obiekt JSON { ... } wokol pozycji pos (plaski, bez zagniezdzen).
        static string ObjectAround(string text, int pos)
        {
            int start = text.LastIndexOf('{', pos);
            int end = text.IndexOf('}', pos);
            if (start < 0 || end < 0 || end - start > 4000) return "";
            return text.Substring(start, end - start + 1);
        }

        static void ScanDiscordText(string text, string label, Dictionary<string, DiscordHit> map, List<DiscordHit> order)
        {
            // 1) Lista kont z przelacznika kont (MultiAccountStore) - tu sa wszystkie zalogowane konta
            int from = 0;
            while (true)
            {
                int i = text.IndexOf("MultiAccountStore", from, StringComparison.Ordinal);
                if (i < 0) break;
                from = i + 17;
                int len = Math.Min(12000, text.Length - i);
                string win = text.Substring(i, len);
                foreach (Match m in DiscordJsonIdRe.Matches(win))
                {
                    string obj = ObjectAround(win, m.Index);
                    Match un = DiscordUserNameRe.Match(obj);
                    if (!un.Success) continue; // konta w przelaczniku zawsze maja username - reszta to inne obiekty
                    Match av = DiscordAvatarRe.Match(obj);
                    AddDiscord(map, order, label, m.Groups[1].Value, un.Groups[1].Value, av.Success ? av.Groups[1].Value : "");
                }
            }
            // 2) Ostatnio zalogowany (user_id_cache) - takze stare wpisy zostawione w plikach
            foreach (Match m in DiscordIdRe.Matches(text))
                AddDiscord(map, order, label, m.Groups[1].Value, "", "");
        }

        static int dDirs, dFiles, dLocked, dEntries;
        public static string DiscordNote = "";

        static readonly Regex DiscordSentryRe = new Regex("\"user\"\\s*:\\s*\\{[^}]{0,300}?\"id\"\\s*:\\s*\"(\\d{17,20})\"(?:[^}]{0,200}?\"username\"\\s*:\\s*\"([^\"\\\\]{1,64})\")?", RegexOptions.Compiled);
        static readonly Regex DiscordIdOnlyRe = new Regex("(\\d{17,20})", RegexOptions.Compiled);

        // Poprawnie sparsowany JSON z MultiAccountStore: kazdy obiekt z "id" (snowflake) i "username" to konto z przelacznika.
        static void WalkDiscordJson(object node, string label, Dictionary<string, DiscordHit> map, List<DiscordHit> order, int depth)
        {
            if (depth > 12 || node == null) return;
            Dictionary<string, object> dict = node as Dictionary<string, object>;
            if (dict != null)
            {
                object idv, unv;
                if (dict.TryGetValue("id", out idv) && dict.TryGetValue("username", out unv))
                {
                    string id = idv as string, un = unv as string;
                    if (id != null && un != null && Regex.IsMatch(id, "^\\d{17,20}$"))
                    {
                        object av; dict.TryGetValue("avatar", out av);
                        string avs = av as string ?? "";
                        if (!Regex.IsMatch(avs, "^[A-Za-z0-9_]{16,40}$")) avs = "";
                        AddDiscord(map, order, label, id, un.Length > 64 ? un.Substring(0, 64) : un, avs);
                    }
                }
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    if (SkipKeys.IsMatch(kv.Key)) continue;
                    WalkDiscordJson(kv.Value, label, map, order, depth + 1);
                }
                return;
            }
            string str = node as string;
            if (str != null) return;
            System.Collections.IEnumerable list = node as System.Collections.IEnumerable;
            if (list != null) foreach (object o in list) WalkDiscordJson(o, label, map, order, depth + 1);
        }

        static void HandleDiscordEntry(byte[] k, byte[] v, string label, Dictionary<string, DiscordHit> map, List<DiscordHit> order)
        {
            string key = LevelDb.DecodeKey(k);
            bool multi = key.IndexOf("MultiAccountStore", StringComparison.Ordinal) >= 0;
            bool cache = key.IndexOf("user_id_cache", StringComparison.Ordinal) >= 0;
            if (!multi && !cache) return;
            dEntries++;
            string val = LevelDb.DecodeValue(v);
            if (multi)
            {
                bool ok = false;
                try
                {
                    int s = val.IndexOf('{');
                    if (s >= 0)
                    {
                        object o = Json().DeserializeObject(val.Substring(s));
                        WalkDiscordJson(o, label, map, order, 0);
                        ok = true;
                    }
                }
                catch (Exception) { }
                if (!ok) ScanDiscordText("MultiAccountStore" + val, label, map, order);
            }
            else
            {
                Match m = DiscordIdOnlyRe.Match(val);
                if (m.Success) AddDiscord(map, order, label, m.Groups[1].Value, "", "");
            }
        }

        static void ScanDiscordDir(string dir, string label, HashSet<string> doneDirs, Dictionary<string, DiscordHit> map, List<DiscordHit> order)
        {
            if (!Directory.Exists(dir) || !doneDirs.Add(dir.TrimEnd('\\'))) return;
            dDirs++;
            string[] files;
            try { files = Directory.GetFiles(dir); } catch (Exception) { dLocked++; return; }
            foreach (string f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".ldb" && ext != ".log" && ext != ".sst") continue;
                byte[] data;
                try
                {
                    FileInfo fi = new FileInfo(f);
                    if (fi.Length > 96L * 1024 * 1024) continue;
                    using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        fs.CopyTo(ms);
                        data = ms.ToArray();
                    }
                }
                catch (Exception) { dLocked++; continue; }
                dFiles++;
                try
                {
                    // 1) wlasciwy parser LevelDB (rozpakowuje Snappy) - klucze MultiAccountStore i user_id_cache
                    LevelDb.ReadFile(f, data, delegate (byte[] k, byte[] v)
                    {
                        try { HandleDiscordEntry(k, v, label, map, order); } catch (Exception) { }
                    });
                    // 2) zapas: surowy tekst (gdy plik jest uszkodzony albo ma nietypowy uklad)
                    int n = 0;
                    for (int i = 0; i < data.Length; i++) if (data[i] != 0) data[n++] = data[i];
                    string text = Encoding.UTF8.GetString(data, 0, n);
                    if (text.IndexOf("user_id_cache", StringComparison.Ordinal) < 0 && text.IndexOf("MultiAccountStore", StringComparison.Ordinal) < 0) continue;
                    ScanDiscordText(text, label, map, order);
                }
                catch (Exception) { }
            }
        }

        static List<string[]> ScanDiscord()
        {
            Dictionary<string, DiscordHit> map = new Dictionary<string, DiscordHit>();
            List<DiscordHit> order = new List<DiscordHit>();
            HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            dDirs = 0; dFiles = 0; dLocked = 0; dEntries = 0; DiscordNote = "";
            string ap = AppData();
            string lap = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            // aplikacje Discord i popularne klienty (Roaming)
            string[][] apps = new string[][]
            {
                new string[] { "discord", "Discord" }, new string[] { "discordcanary", "Discord Canary" },
                new string[] { "discordptb", "Discord PTB" }, new string[] { "discorddevelopment", "Discord Development" },
                new string[] { "vesktop", "Vesktop" }, new string[] { "legcord", "Legcord" },
                new string[] { "ArmCord", "ArmCord" }, new string[] { "WebCord", "WebCord" },
                new string[] { "Lightcord", "Lightcord" }, new string[] { "dorion", "Dorion" }
            };
            // dodatkowo: kazdy folder w Roaming/Local z "cord" w nazwie (Discord, Lightcord, Legcord, WebCord...) i Vesktop
            List<string[]> appList = new List<string[]>(apps);
            foreach (string baseDir in new string[] { ap, lap })
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(baseDir))
                    {
                        string nm = Path.GetFileName(d);
                        if (nm.IndexOf("cord", StringComparison.OrdinalIgnoreCase) < 0 && nm.IndexOf("vesktop", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (appList.Any(x => string.Equals(x[0], nm, StringComparison.OrdinalIgnoreCase) && baseDir == ap)) continue;
                        appList.Add(new string[] { nm, nm, baseDir });
                    }
                }
                catch (Exception) { }
            }
            foreach (string[] a in appList)
            {
                string root = Path.Combine(a.Length > 2 ? a[2] : ap, a[0]);
                foreach (string sub in new string[] { "", "sessionData" })
                {
                    string r = sub.Length == 0 ? root : Path.Combine(root, sub);
                    ScanDiscordDir(Path.Combine(r, "Local Storage", "leveldb"), a[1], done, map, order);
                    ScanDiscordDir(Path.Combine(r, "Session Storage"), a[1], done, map, order);
                }
            }

            // Discord w przegladarkach (discord.com)
            string[][] browsers = new string[][]
            {
                new string[] { Path.Combine(lap, "Google", "Chrome", "User Data"), "Chrome" },
                new string[] { Path.Combine(lap, "Microsoft", "Edge", "User Data"), "Edge" },
                new string[] { Path.Combine(lap, "BraveSoftware", "Brave-Browser", "User Data"), "Brave" },
                new string[] { Path.Combine(lap, "Vivaldi", "User Data"), "Vivaldi" },
                new string[] { Path.Combine(lap, "Yandex", "YandexBrowser", "User Data"), "Yandex" },
                new string[] { Path.Combine(lap, "Google", "Chrome Beta", "User Data"), "Chrome Beta" },
                new string[] { Path.Combine(lap, "Chromium", "User Data"), "Chromium" },
                new string[] { Path.Combine(ap, "Opera Software", "Opera Stable"), "Opera" },
                new string[] { Path.Combine(ap, "Opera Software", "Opera GX Stable"), "Opera GX" }
            };
            foreach (string[] b in browsers)
            {
                if (!Directory.Exists(b[0])) continue;
                List<string> profiles = new List<string> { b[0] };
                try
                {
                    foreach (string d in Directory.GetDirectories(b[0]))
                    {
                        string name = Path.GetFileName(d);
                        if (name == "Default" || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)) profiles.Add(d);
                    }
                }
                catch (Exception) { }
                foreach (string pr in profiles)
                {
                    ScanDiscordDir(Path.Combine(pr, "Local Storage", "leveldb"), b[1] + " (web)", done, map, order);
                    ScanDiscordDir(Path.Combine(pr, "Session Storage"), b[1] + " (web)", done, map, order);
                }
            }

            // 2) pliki cache i Sentry klientow Discorda (odpowiedzi /users/@me, kontekst uzytkownika)
            int cacheFiles = 0;
            foreach (string[] a in appList)
            {
                string root = Path.Combine(a.Length > 2 ? a[2] : ap, a[0]);
                foreach (string sub in new string[] { "Cache\\Cache_Data", "Cache", "sentry", "sessionData\\Cache\\Cache_Data", "sessionData\\sentry" })
                {
                    string dir = Path.Combine(root, sub);
                    if (!Directory.Exists(dir)) continue;
                    string[] cfiles;
                    try { cfiles = Directory.GetFiles(dir); } catch (Exception) { continue; }
                    foreach (string f in cfiles)
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(f);
                            if (fi.Length < 64 || fi.Length > 48L * 1024 * 1024) continue;
                            byte[] data;
                            using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (MemoryStream ms = new MemoryStream()) { fs.CopyTo(ms); data = ms.ToArray(); }
                            cacheFiles++;
                            string lab = a[1] + " (" + (sub.IndexOf("sentry", StringComparison.Ordinal) >= 0 ? "sentry" : "cache") + ")";
                            DiscordMem.ScanBuffer(data, data.Length, 0, data.Length,
                                delegate (string id, string un, string av) { AddDiscord(map, order, lab, id, un, av); });
                            if (sub.IndexOf("sentry", StringComparison.Ordinal) >= 0)
                            {
                                string txt = Encoding.UTF8.GetString(data);
                                foreach (Match m in DiscordSentryRe.Matches(txt))
                                    AddDiscord(map, order, lab, m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : "", "");
                            }
                        }
                        catch (Exception) { }
                    }
                }
            }

            // 3) pamiec dzialajacych procesow (Discord, Vesktop..., przegladarki) - konta zaladowane teraz, nawet gdy pliki sa puste
            int memProcs = 0, memDenied = 0;
            try
            {
                DiscordMem.Report mr = DiscordMem.ScanRunning(
                    delegate (string lab, string id, string un, string av) { AddDiscord(map, order, lab, id, un, av); }, 30000);
                memProcs = mr.Procs; memDenied = mr.Denied;
            }
            catch (Exception) { }

            // 4) Discord jest zainstalowany, ale jego dane lokalne zniknely - moze zostaly wyczyszczone
            bool cleared = false;
            try
            {
                string dr = Path.Combine(ap, "discord");
                if (Directory.Exists(dr) && !Directory.Exists(Path.Combine(dr, "Local Storage", "leveldb"))) cleared = true;
            }
            catch (Exception) { }

            if (order.Count == 0)
                DiscordNote = dDirs == 0
                    ? "No Discord data folders found on this PC (checked the desktop app, Vesktop-like clients and Chromium browsers)."
                    : "Checked " + dDirs + " Discord data folder(s), " + dFiles + " file(s) read" + (dLocked > 0 ? ", " + dLocked + " locked/unreadable" : "")
                      + ", but no account entries were found. Make sure the player was logged in on this PC; if files were locked, close Discord and scan again.";
            if (order.Count == 0 && memProcs > 0) DiscordNote += " Also checked memory of " + memProcs + " running process(es).";
            if (memDenied > 0) DiscordNote += " " + memDenied + " process(es) could not be read - run as administrator for a fuller scan.";
            if (cleared) DiscordNote += " Discord's Local Storage folder is missing - its data may have been cleared.";
            else if (dLocked > 0)
                DiscordNote = dLocked + " Discord file(s) were locked or unreadable - close Discord and scan again to be sure nothing is missing.";

            List<string[]> results = new List<string[]>();
            foreach (DiscordHit h in order.OrderByDescending(x => !string.IsNullOrEmpty(x.Username)).ThenBy(x => x.Username, StringComparer.OrdinalIgnoreCase))
                results.Add(new string[] { string.Join(", ", h.Labels.ToArray()), h.Id, h.Username, h.Avatar, Ids.SnowflakeDate(h.Id) });
            return results;
        }

        // ---- Mojang: UUID -> nick ----
        static string FetchName(string url, ref bool rateLimited, out bool definitive)
        {
            definitive = false;
            try
            {
                ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 6000;
                req.UserAgent = "AltScan";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode == 204) { definitive = true; return null; }
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        Dictionary<string, object> d = Json().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                        object name;
                        if (d != null && d.TryGetValue("name", out name)) return name as string;
                    }
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse hr = ex.Response as HttpWebResponse;
                if (hr != null)
                {
                    int code = (int)hr.StatusCode;
                    if (code == 429) rateLimited = true;
                    else if (code == 404 || code == 400) definitive = true; // takiego konta nie ma
                }
            }
            catch (Exception) { }
            return null;
        }

        static string ResolveUuid(string uuid, ref bool rateLimited)
        {
            string[] urls = new string[]
            {
                "https://sessionserver.mojang.com/session/minecraft/profile/" + uuid,
                "https://api.minecraftservices.com/minecraft/profile/lookup/" + uuid
            };
            foreach (string url in urls)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    bool definitive;
                    string name = FetchName(url, ref rateLimited, out definitive);
                    if (name != null) return name;
                    if (rateLimited || definitive) break;
                }
                if (rateLimited) break;
            }
            return null;
        }

        // ---- historia nickow ----
        static object FetchJson(string url, ref bool rateLimited)
        {
            try
            {
                ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 6000;
                req.UserAgent = "AltScan";
                req.Accept = "application/json";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    JavaScriptSerializer js = Json();
                    js.MaxJsonLength = int.MaxValue;
                    return js.DeserializeObject(sr.ReadToEnd());
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse hr = ex.Response as HttpWebResponse;
                if (hr != null && (int)hr.StatusCode == 429) rateLimited = true;
            }
            catch (Exception) { }
            return null;
        }

        // szuka tablicy wpisow z nickiem ("username"/"name"), ktorej klucz zawiera "name" (usernames, username_history, name_history...)
        static List<Dictionary<string, object>> FindNameArray(object node, string parentKey, int depth)
        {
            if (node == null || depth > 6) return null;
            Dictionary<string, object> d = node as Dictionary<string, object>;
            if (d != null)
            {
                foreach (KeyValuePair<string, object> kv in d)
                {
                    List<Dictionary<string, object>> r = FindNameArray(kv.Value, kv.Key.ToLowerInvariant(), depth + 1);
                    if (r != null) return r;
                }
                return null;
            }
            System.Collections.IEnumerable en = node as System.Collections.IEnumerable;
            if (en != null && !(node is string))
            {
                List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
                foreach (object o in en)
                {
                    Dictionary<string, object> e = o as Dictionary<string, object>;
                    if (e != null && (e.ContainsKey("username") || e.ContainsKey("name"))) items.Add(e);
                }
                if (items.Count > 0 && parentKey.Contains("name")) return items;
                foreach (object o in en)
                {
                    List<Dictionary<string, object>> r = FindNameArray(o, parentKey, depth + 1);
                    if (r != null) return r;
                }
            }
            return null;
        }

        static string HistDate(Dictionary<string, object> e)
        {
            string[] keys = { "changed_at", "changedAt", "changedToAt", "changed_to_at", "changed" };
            foreach (string k in keys)
            {
                object v;
                if (!e.TryGetValue(k, out v) || v == null) continue;
                try
                {
                    string str = v as string;
                    if (str != null)
                    {
                        DateTime dt;
                        if (DateTime.TryParse(str, System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out dt))
                            return dt.ToString("yyyy-MM-dd");
                        long n;
                        if (long.TryParse(str, out n)) v = n; else continue;
                    }
                    long ms = Convert.ToInt64(v);
                    if (ms <= 0) continue;
                    if (ms < 100000000000L) ms *= 1000; // sekundy -> ms
                    return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToString("yyyy-MM-dd");
                }
                catch (Exception) { }
            }
            return "";
        }

        // zwraca {nick, data} od najstarszego; pierwszy nick (oryginalny) zwykle nie ma daty
        static List<string[]> FetchHistory(string uuid, ref bool rateLimited)
        {
            string[] urls =
            {
                "https://api.crafty.gg/api/v2/players/" + uuid,
                "https://laby.net/api/v3/user/" + uuid + "/profile"
            };
            foreach (string url in urls)
            {
                object root = FetchJson(url, ref rateLimited);
                if (rateLimited) return null;
                if (root == null) continue;
                List<Dictionary<string, object>> arr = FindNameArray(root, "", 0);
                if (arr == null) continue;
                List<string[]> list = new List<string[]>();
                foreach (Dictionary<string, object> e in arr)
                {
                    object nm;
                    if (!e.TryGetValue("username", out nm) || !(nm is string)) e.TryGetValue("name", out nm);
                    string name = nm as string;
                    if (string.IsNullOrEmpty(name)) continue;
                    list.Add(new string[] { name, HistDate(e) });
                }
                if (list.Count == 0) continue;
                return list.Select((x, i) => new { x, i }).OrderBy(p => p.x[1], StringComparer.Ordinal).ThenBy(p => p.i).Select(p => p.x).ToList();
            }
            return null;
        }

        // konta premium dostaja pelna historie nickow; wiersze, ktore sa tylko starym nickiem takiego konta, nie sa osobnymi kontami
        static void AttachHistories(ScanResult res, Dictionary<string, List<string[]>> histories)
        {
            if (histories.Count == 0) return;
            foreach (Account a in res.Accounts)
            {
                List<string[]> h;
                if (a.Kind == "premium" && a.Uuid.Length > 0 && histories.TryGetValue(a.Uuid, out h)) a.NameHistory = h;
            }
            Dictionary<string, Account> oldToOwner = new Dictionary<string, Account>(StringComparer.OrdinalIgnoreCase);
            foreach (Account p in res.Accounts)
            {
                foreach (string[] e in p.NameHistory)
                    if (!string.Equals(e[0], p.Nick, StringComparison.OrdinalIgnoreCase) && !oldToOwner.ContainsKey(e[0])) oldToOwner[e[0]] = p;
            }
            if (oldToOwner.Count == 0) return;
            List<Account> keep = new List<Account>();
            foreach (Account a in res.Accounts)
            {
                Account owner;
                if (a.Kind != "premium" && oldToOwner.TryGetValue(a.Nick, out owner) && owner != a)
                {
                    res.OldNicksHidden.Add(a.Nick + " -> " + owner.Nick);
                    owner.MergedNicks.Add(a.Nick);
                    foreach (string src in a.Sources)
                    {
                        string tagged = src + " (as " + a.Nick + ")";
                        if (!owner.Sources.Contains(tagged)) owner.Sources.Add(tagged);
                    }
                    // trafienie w szukany nick nie moze zniknac razem z wierszem
                    if (a.Match != null && (owner.Match == null || a.Score > owner.Score))
                    {
                        owner.Match = a.Match;
                        owner.Score = a.Score;
                        owner.Targets = a.Targets;
                    }
                    continue;
                }
                keep.Add(a);
            }
            res.Accounts = keep;
        }

        // ---- uprawnienia ----
        public static bool IsAdmin()
        {
            try
            {
                return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception) { return false; }
        }

        // ---- USN Journal ----
        static List<string> SplitCsv(string line)
        {
            List<string> cols = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else q = false;
                    }
                    else cur.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { cols.Add(cur.ToString()); cur.Length = 0; }
                else cur.Append(c);
            }
            cols.Add(cur.ToString());
            return cols;
        }

        static List<string[]> ScanUsn(string drive, out string error, out string firstStamp)
        {
            error = null;
            firstStamp = null;
            List<string[]> hits = new List<string[]>();
            if (!IsAdmin())
            {
                error = "USN Journal could not be read.";
                return hits;
            }
            Process p;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("fsutil", "usn readjournal " + drive + " csv");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                p = Process.Start(psi);
            }
            catch (Exception ex)
            {
                error = "Could not run fsutil: " + ex.Message;
                return hits;
            }
            int iName = -1, iReason = -1, iTime = -1, iCode = -1, ncols = 0;
            bool haveHeader = false, firstLine = true;
            Regex reasonRe = new Regex("delete|rename|usun|usuń|usuni|nazw", RegexOptions.IgnoreCase);
            string line;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                List<string> cols = SplitCsv(line);
                if (!haveHeader)
                {
                    for (int i = 0; i < cols.Count; i++)
                    {
                        string h = cols[i].Trim().ToLowerInvariant();
                        if (h == "file name") iName = i;
                        else if (h == "reason") iReason = i;
                        else if (h == "reason code") iCode = i;
                        else if (h == "time stamp") iTime = i;
                    }
                    if (iName >= 0) { haveHeader = true; ncols = cols.Count; }
                    else if (firstLine && cols.Count >= 9)
                    {
                        // naglowek w innym jezyku - stala kolejnosc kolumn fsutil:
                        // Usn, File name, File name length, Reason code, Reason, Time stamp, ...
                        iName = 1; iCode = 3; iReason = 4; iTime = 5;
                        haveHeader = true; ncols = cols.Count;
                    }
                    firstLine = false;
                    continue;
                }
                if (cols.Count != ncols) continue;
                string fname = cols[iName];
                string reason = iReason >= 0 ? cols[iReason] : "";
                string stamp = iTime >= 0 ? cols[iTime] : "";
                if (firstStamp == null && stamp.Length > 0) firstStamp = stamp;
                bool del = reasonRe.IsMatch(reason);
                if (!del && iCode >= 0)
                {
                    string c = cols[iCode].Trim();
                    if (c.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) c = c.Substring(2);
                    uint code;
                    if (uint.TryParse(c, System.Globalization.NumberStyles.HexNumber, null, out code))
                        del = (code & 0x200) != 0 || (code & 0x1000) != 0 || (code & 0x2000) != 0; // delete, rename old/new
                }
                if (!del) continue;
                string low = fname.ToLowerInvariant();
                bool kw = false;
                foreach (string k in UsnKeywords) { if (low.Contains(k)) { kw = true; break; } }
                if (!kw && low.EndsWith(".pf") && low.Contains("-")) kw = true;
                if (!kw) continue;
                hits.Add(new string[] { stamp, fname, reason });
                if (hits.Count > 5000) hits.RemoveAt(0);
            }
            try { p.WaitForExit(); } catch (Exception) { }
            if (!haveHeader)
            {
                error = "fsutil returned no readable data (different output format?).";
                return hits;
            }
            // najnowsze na gorze, bez powtorzen tej samej nazwy z tym samym powodem; wazne pliki (listy kont) najpierw
            List<string[]> uniq = new List<string[]>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                string key = hits[i][1] + "|" + hits[i][2];
                if (seen.Add(key)) uniq.Add(hits[i]);
            }
            Func<string[], bool> strong = h =>
            {
                string lw = h[1].ToLowerInvariant();
                foreach (string k in UsnStrong) if (lw.Contains(k)) return true;
                return false;
            };
            List<string[]> ordered = uniq.Where(strong).Concat(uniq.Where(h => !strong(h))).ToList();
            if (ordered.Count > 300) ordered.RemoveRange(300, ordered.Count - 300);
            return ordered;
        }

        // ---- historia komputera (lokalny plik, zgodny z wersją Python) ----
        public static string HistoryPath() { return Path.Combine(AppData(), "AltScan", "history.json"); }

        static string MachineHash()
        {
            string raw = null;
            try
            {
                using (RegistryKey bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = bk.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("MachineGuid");
                        if (v != null) raw = v.ToString();
                    }
                }
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(raw)) raw = Environment.MachineName;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes("altscan|" + raw));
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        static Dictionary<string, object> LoadHistory(string path, string mh, out string warning)
        {
            warning = null;
            if (!File.Exists(path))
            {
                Dictionary<string, object> fresh = new Dictionary<string, object>();
                fresh["version"] = 1;
                fresh["machine"] = mh;
                fresh["entries"] = new Dictionary<string, object>();
                return fresh;
            }
            Dictionary<string, object> data = null;
            try
            {
                data = Json().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (Exception)
            {
                warning = "The history file is corrupted - it was not changed.";
                return null;
            }
            object machine;
            if (data == null || !data.TryGetValue("machine", out machine) || !string.Equals(machine as string, mh, StringComparison.Ordinal))
            {
                warning = "The history file comes from ANOTHER computer (or was copied) - it was not used or changed.";
                return null;
            }
            object entries;
            if (!data.TryGetValue("entries", out entries) || !(entries is Dictionary<string, object>))
                data["entries"] = new Dictionary<string, object>();
            return data;
        }

        static void UpdateHistory(Dictionary<string, object> data, Dictionary<string, HashSet<string>> current,
            List<string> present, List<PastEntry> past)
        {
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            Dictionary<string, object> entries = (Dictionary<string, object>)data["entries"];
            foreach (KeyValuePair<string, HashSet<string>> kv in current)
            {
                Dictionary<string, object> e = null;
                object o;
                if (entries.TryGetValue(kv.Key, out o)) e = o as Dictionary<string, object>;
                if (e == null)
                {
                    e = new Dictionary<string, object>();
                    e["first"] = now;
                    entries[kv.Key] = e;
                }
                e["last"] = now;
                HashSet<string> src = new HashSet<string>(kv.Value);
                object so;
                if (e.TryGetValue("sources", out so) && !(so is string))
                {
                    System.Collections.IEnumerable en = so as System.Collections.IEnumerable;
                    if (en != null)
                    {
                        foreach (object x in en)
                        {
                            string xs = x as string;
                            if (xs != null) src.Add(xs);
                        }
                    }
                }
                List<string> sl = new List<string>(src);
                sl.Sort(StringComparer.Ordinal);
                e["sources"] = sl;
            }
            List<string> keys = new List<string>(entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                if (current.ContainsKey(key)) { present.Add(key); continue; }
                Dictionary<string, object> e2 = entries[key] as Dictionary<string, object>;
                string first = "?", last = "?";
                if (e2 != null)
                {
                    object v;
                    if (e2.TryGetValue("first", out v) && v != null) first = v.ToString();
                    if (e2.TryGetValue("last", out v) && v != null) last = v.ToString();
                }
                bool onlyCache = false;
                object so2;
                if (e2 != null && e2.TryGetValue("sources", out so2) && !(so2 is string))
                {
                    System.Collections.IEnumerable en2 = so2 as System.Collections.IEnumerable;
                    if (en2 != null)
                    {
                        int cc = 0;
                        bool allCache = true;
                        foreach (object y in en2)
                        {
                            cc++;
                            if (!string.Equals(y as string, "Minecraft (usercache)", StringComparison.Ordinal)) allCache = false;
                        }
                        onlyCache = cc > 0 && allCache;
                    }
                }
                if (onlyCache) continue;
                int idx = key.IndexOf(':');
                PastEntry pe = new PastEntry();
                pe.Kind = idx > 0 ? key.Substring(0, idx) : "nick";
                pe.Value = idx > 0 ? key.Substring(idx + 1) : key;
                pe.First = first;
                pe.Last = last;
                past.Add(pe);
            }
        }

        public static bool ForgetHistory()
        {
            string hp = HistoryPath();
            if (!File.Exists(hp)) return false;
            File.Delete(hp);
            return true;
        }

        // ---- całość ----
        static void AddTo(Dictionary<string, HashSet<string>> d, string key, string src)
        {
            HashSet<string> set;
            if (!d.TryGetValue(key, out set))
            {
                set = new HashSet<string>();
                d[key] = set;
            }
            set.Add(src);
        }

        static List<Account> BuildAccounts(Dictionary<string, HashSet<string>> d, List<string> targets)
        {
            List<Account> list = new List<Account>();
            foreach (KeyValuePair<string, HashSet<string>> kv in d)
            {
                Account a = new Account();
                a.Nick = kv.Key;
                a.Sources = new List<string>(kv.Value);
                a.Sources.Sort(StringComparer.Ordinal);
                foreach (string t in targets)
                {
                    double sc = MatchScore(t, kv.Key);
                    if (sc < 0.75) continue;
                    a.Targets.Add(t);
                    if (sc > a.Score) a.Score = sc;
                    if (string.Equals(t, kv.Key, StringComparison.OrdinalIgnoreCase)) a.Match = "exact";
                    else if (a.Match == null) a.Match = "similar";
                }
                list.Add(a);
            }
            return list.OrderBy(x => x.Match == null).ThenByDescending(x => x.Score).ThenBy(x => x.Nick, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // UUID, rodzaj konta (premium / bez licencji) i dawne nicki - na podstawie tego, co zapisaly launchery i co odpowiedzial Mojang
        static void EnrichAccounts(List<Account> list, Dictionary<string, string> nickUuid, Dictionary<string, List<string>> aliases,
            HashSet<string> resolvedUuids)
        {
            foreach (Account a in list)
            {
                string u;
                if (nickUuid.TryGetValue(a.Nick, out u))
                {
                    a.Uuid = u;
                    if (string.Equals(u, Ids.OfflineUuid(a.Nick), StringComparison.Ordinal)) a.Kind = "offline";
                    else if (resolvedUuids.Contains(u)) a.Kind = "premium";
                }
                List<string> al;
                if (aliases.TryGetValue(a.Nick, out al)) a.Aliases = al;
            }
        }

        public static ScanResult Run(ScanOptions o, Action<int, string> progress)
        {
            ScanResult res = new ScanResult();
            Dictionary<string, HashSet<string>> seen = new Dictionary<string, HashSet<string>>();
            Dictionary<string, HashSet<string>> names = new Dictionary<string, HashSet<string>>();
            Dictionary<string, HashSet<string>> uuids = new Dictionary<string, HashSet<string>>();
            Dictionary<string, string> nickUuid = new Dictionary<string, string>(StringComparer.Ordinal);
            List<string> gameDirs = new List<string>();
            List<ProcRow> memTargets = new List<ProcRow>();

            if (o.Minecraft)
            {
                progress(0, "run");
                try
                {
                    foreach (LauncherHit h in ScanJsonFiles())
                    {
                        if (h.IsCache)
                        {
                            foreach (string sn in h.Names) AddTo(seen, sn, "usercache");
                            continue;
                        }
                        foreach (string n in h.Names) AddTo(names, n, h.Launcher);
                        foreach (string u in h.Uuids) AddTo(uuids, u, h.Launcher);
                        foreach (string[] pr in h.Pairs) nickUuid[pr[0]] = pr[1];
                    }

                    // menedzery altow (Meteor, Wurst, LiquidBounce, listy alts.txt...) i foldery cheatow
                    foreach (NameHit nh in AltFiles.Collect(res.Traces)) AddTo(names, nh.Nick, nh.Source);

                    // uruchomiona gra: nick/UUID z argumentow procesu
                    List<ProcRow> procs = Procs.List();
                    List<ActiveSession> sessions = Procs.Sessions(procs);
                    foreach (ActiveSession se in sessions)
                    {
                        string who = se.Nick.Length > 0 ? se.Nick : "(no --username)";
                        string det = "pid " + se.Pid + (se.Parent.Length > 0 ? "  ·  started by " + se.Parent : "")
                            + (se.Version.Length > 0 ? "  ·  version " + se.Version : "") + (se.GameDir.Length > 0 ? "  ·  " + se.GameDir : "");
                        res.Traces.Add(new TraceHit("session", 0, "Running " + se.Process + ": " + who, det));
                        if (se.Nick.Length > 0)
                        {
                            AddTo(names, se.Nick, "running game (" + (se.Parent.Length > 0 ? se.Parent : se.Process) + ")");
                            if (se.Uuid.Length > 0) { nickUuid[se.Nick] = se.Uuid; AddTo(uuids, se.Uuid, "running game"); }
                        }
                        if (se.GameDir.Length > 0 && !gameDirs.Contains(se.GameDir)) gameDirs.Add(se.GameDir);
                    }
                    string running = Procs.RunningLaunchers(procs);
                    if (running.Length > 0) res.Traces.Add(new TraceHit("session", 0, "Launchers running now", running));
                    memTargets = Procs.MemoryTargets(procs);
                    progress(0, "done");
                }
                catch (Exception) { progress(0, "err"); }

                progress(1, "run");
                try
                {
                    foreach (KeyValuePair<string, HashSet<string>> kv in ScanLogs(gameDirs))
                        foreach (string s in kv.Value) AddTo(names, kv.Key, "logs: " + s);

                    // pamiec launcherow i javaw - ten sam pomysl co w mc_alts_detection, ale dla wszystkich procesow i obu kodowan
                    Stopwatch clock = Stopwatch.StartNew();
                    foreach (ProcRow mp in memTargets)
                    {
                        if (clock.ElapsedMilliseconds > 40000) break;
                        bool java = mp.Name.StartsWith("java", StringComparison.OrdinalIgnoreCase);
                        Dictionary<string, HashSet<string>> mem = MemScan.ScanProcess(mp.Pid, java ? 6L * 1024 * 1024 * 1024 : 1536L * 1024 * 1024, clock, 40000);
                        foreach (KeyValuePair<string, HashSet<string>> kv in mem)
                            foreach (string lab in kv.Value) AddTo(names, kv.Key, "memory: " + mp.Name + " (" + lab + ")");
                    }
                    progress(1, "done");
                }
                catch (Exception) { progress(1, "err"); }
            }
            else { progress(0, "skip"); progress(1, "skip"); }

            List<string[]> disc = new List<string[]>();
            if (o.Discord)
            {
                progress(2, "run");
                try { disc = ScanDiscord(); res.Discord = disc; res.DiscordNote = DiscordNote; progress(2, "done"); }
                catch (Exception) { progress(2, "err"); }
            }
            else progress(2, "skip");

            HashSet<string> resolvedUuids = new HashSet<string>();
            Dictionary<string, List<string[]>> histories = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);
            Dictionary<string, List<string>> aliases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (o.Mojang && uuids.Count > 0)
            {
                progress(3, "run");
                try
                {
                    bool rate = false;
                    List<string> keys = new List<string>(uuids.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    if (keys.Count > 60) keys.RemoveRange(60, keys.Count - 60);
                    foreach (string u in keys)
                    {
                        if (rate)
                        {
                            res.MojangNote = "Mojang rate-limited the requests. Some UUIDs could not be resolved.";
                            break;
                        }
                        string name = ResolveUuid(u, ref rate);
                        List<string> srcs = new List<string>(uuids[u]);
                        srcs.Sort(StringComparer.Ordinal);
                        if (name != null)
                        {
                            resolvedUuids.Add(u);
                            AddTo(names, name, "UUID: " + string.Join(", ", srcs.ToArray()));
                            nickUuid[name] = u;
                            // launcher mogl zapamietac stary nick tego samego UUID - to to samo konto po zmianie nicku, nie alt
                            List<string> olds = new List<string>();
                            foreach (KeyValuePair<string, string> pr in nickUuid)
                                if (pr.Value == u && !string.Equals(pr.Key, name, StringComparison.Ordinal)) olds.Add(pr.Key);
                            foreach (string old in olds)
                            {
                                HashSet<string> oldSrc;
                                if (names.TryGetValue(old, out oldSrc))
                                {
                                    foreach (string sr in oldSrc) AddTo(names, name, sr + " (as " + old + ")");
                                    names.Remove(old);
                                }
                                nickUuid.Remove(old);
                                List<string> al;
                                if (!aliases.TryGetValue(name, out al)) { al = new List<string>(); aliases[name] = al; }
                                if (!al.Contains(old)) al.Add(old);
                            }
                        }
                        else
                        {
                            UnresolvedUuid uu = new UnresolvedUuid();
                            uu.Uuid = u;
                            uu.Sources = srcs;
                            res.Unresolved.Add(uu);
                        }
                    }
                    // pelna historia nickow kont premium (crafty.gg, awaryjnie laby.net) - potrzebna do zlaczenia starych nickow
                    Stopwatch hc = Stopwatch.StartNew();
                    int fetched = 0;
                    foreach (string u in new List<string>(resolvedUuids))
                    {
                        if (rate || fetched >= 25 || hc.ElapsedMilliseconds > 25000) break;
                        fetched++;
                        List<string[]> h = FetchHistory(u, ref rate);
                        if (h != null) histories[u] = h;
                    }
                    progress(3, "done");
                }
                catch (Exception) { progress(3, "err"); }
            }
            else progress(3, "skip");

            res.Accounts = BuildAccounts(names, o.Targets);
            EnrichAccounts(res.Accounts, nickUuid, aliases, resolvedUuids);
            AttachHistories(res, histories);
            res.Seen = BuildAccounts(seen, o.Targets);

            if (o.History)
            {
                progress(4, "run");
                try
                {
                    res.HistoryEnabled = true;
                    string hp = HistoryPath();
                    res.HistoryPath = hp;
                    string warn;
                    Dictionary<string, object> data = LoadHistory(hp, MachineHash(), out warn);
                    if (data == null) res.HistoryWarning = warn;
                    else
                    {
                        Dictionary<string, HashSet<string>> current = new Dictionary<string, HashSet<string>>();
                        foreach (KeyValuePair<string, HashSet<string>> kv in names) current["nick:" + kv.Key] = kv.Value;
                        foreach (KeyValuePair<string, HashSet<string>> kv in uuids) current["uuid:" + kv.Key] = kv.Value;
                        foreach (string[] d in disc) current["discord:" + d[1]] = new HashSet<string> { d[0] };
                        UpdateHistory(data, current, res.HistoryPresent, res.HistoryPast);
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(hp));
                            File.WriteAllText(hp, Json().Serialize(data), new UTF8Encoding(false));
                        }
                        catch (Exception ex) { res.HistoryWarning = "Could not save history: " + ex.Message; }
                    }
                    progress(4, "done");
                }
                catch (Exception) { progress(4, "err"); }
            }
            else progress(4, "skip");

            if (o.Minecraft || o.Usn)
            {
                progress(5, "run");
                bool failed = false;
                try
                {
                    if (o.Minecraft) SysTraces.Run(res.Traces);
                    if (o.Usn)
                    {
                        res.UsnEnabled = true;
                        string drive = Environment.GetEnvironmentVariable("SystemDrive");
                        if (string.IsNullOrEmpty(drive)) drive = "C:";
                        string err, first;
                        res.UsnHits = ScanUsn(drive, out err, out first);
                        res.UsnError = err;
                        failed = err != null;
                        if (err == null)
                        {
                            SysTraces.JournalCreation(drive, res.Traces);
                            DateTime fs;
                            if (first != null && DateTime.TryParse(first, out fs) && fs > DateTime.Now.AddMinutes(-45) && fs <= DateTime.Now.AddMinutes(5))
                                res.Traces.Add(new TraceHit("tamper", 1, "USN Journal only covers the last minutes",
                                    "oldest record: " + first + "  (the journal may have been cleared)"));
                        }
                    }
                }
                catch (Exception ex) { res.UsnError = ex.Message; failed = true; }
                progress(5, failed ? "err" : "done");
            }
            else progress(5, "skip");

            return res;
        }
    }
}
