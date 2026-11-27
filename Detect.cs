using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AltScan
{
    // Jedna pozycja w zakladce "Traces". Level: 0 = informacja, 1 = wskazowka, 2 = mocny sygnal.
    class TraceHit
    {
        public string Kind, Title, Detail;
        public int Level;
        public TraceHit(string kind, int level, string title, string detail)
        {
            Kind = kind; Level = level; Title = title; Detail = detail;
        }
    }

    class ProcRow
    {
        public int Pid, Ppid;
        public string Name = "", Cmd = "", Exe = "";
    }

    class ActiveSession
    {
        public int Pid;
        public string Process = "", Parent = "", Nick = "", Uuid = "", GameDir = "", Version = "";
    }

    class NameHit
    {
        public string Nick, Source;
    }

    static class Win32Api
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public UIntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        public const uint PROCESS_VM_READ = 0x0010;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern UIntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out MEMORY_BASIC_INFORMATION mbi, UIntPtr len);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstVolumeW(StringBuilder name, uint len);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool FindNextVolumeW(IntPtr h, StringBuilder name, uint len);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FindVolumeClose(IntPtr h);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetVolumePathNamesForVolumeNameW(string volume, char[] buf, uint len, out uint retLen);
    }

    // ===================== Procesy i sesje gry =====================
    static class Procs
    {
        static readonly string[] LauncherNames = new string[]
        {
            "feather launcher.exe", "feather client.exe", "lunar client.exe", "badlion client.exe",
            "minecraftlauncher.exe", "minecraft.exe", "prismlauncher.exe", "multimc.exe", "polymc.exe",
            "atlauncher.exe", "tlauncher.exe", "curseforge.exe", "modrinth app.exe", "gdlauncher.exe",
            "labymodlauncher.exe", "sklauncher.exe"
        };

        static readonly string[] McHints = new string[]
        {
            "minecraft", "--username", "lunar", "feather", "badlion", "net.fabricmc", "forge", "quilt",
            "launchwrapper", "modrinth", "prism", "multimc", "tlauncher", "labymod"
        };

        static readonly Regex UserRe = new Regex(@"--username(?:\s+|=)""?([A-Za-z0-9_]{3,16})(?![A-Za-z0-9_])", RegexOptions.Compiled);
        static readonly Regex UuidRe = new Regex(@"--uuid(?:\s+|=)""?([0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12})", RegexOptions.Compiled);
        static readonly Regex DirRe = new Regex(@"--gameDir(?:\s+|=)(?:""([^""]+)""|(\S+))", RegexOptions.Compiled);
        static readonly Regex VerRe = new Regex(@"--version(?:\s+|=)""?([^\s""]+)", RegexOptions.Compiled);

        public static List<ProcRow> List()
        {
            List<ProcRow> l = new List<ProcRow>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT ProcessId, ParentProcessId, Name, CommandLine, ExecutablePath FROM Win32_Process"))
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementBaseObject o in c)
                    {
                        ProcRow p = new ProcRow();
                        p.Pid = Convert.ToInt32(o["ProcessId"]);
                        p.Ppid = Convert.ToInt32(o["ParentProcessId"]);
                        p.Name = (o["Name"] as string) ?? "";
                        p.Cmd = (o["CommandLine"] as string) ?? "";
                        p.Exe = (o["ExecutablePath"] as string) ?? "";
                        l.Add(p);
                    }
                }
            }
            catch (Exception) { }
            if (l.Count == 0)
            {
                try
                {
                    foreach (Process pr in Process.GetProcesses())
                    {
                        ProcRow p = new ProcRow();
                        p.Pid = pr.Id;
                        p.Name = pr.ProcessName + ".exe";
                        l.Add(p);
                    }
                }
                catch (Exception) { }
            }
            return l;
        }

        static bool IsJava(ProcRow p)
        {
            return p.Name.Equals("javaw.exe", StringComparison.OrdinalIgnoreCase) || p.Name.Equals("java.exe", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsMinecraftJava(ProcRow p)
        {
            if (!IsJava(p)) return false;
            if (p.Cmd.Length == 0) return true; // brak dostepu do linii polecen - wolimy sprawdzic
            string low = p.Cmd.ToLowerInvariant();
            foreach (string h in McHints) if (low.Contains(h)) return true;
            return false;
        }

        static string ParentName(List<ProcRow> all, int ppid)
        {
            foreach (ProcRow p in all) if (p.Pid == ppid) return p.Name;
            return "";
        }

        // Konta z argumentow uruchomionych procesow gry. Tokenow (--accessToken) nie czytamy.
        public static List<ActiveSession> Sessions(List<ProcRow> all)
        {
            List<ActiveSession> res = new List<ActiveSession>();
            foreach (ProcRow p in all)
            {
                if (!IsMinecraftJava(p)) continue;
                ActiveSession s = new ActiveSession();
                s.Pid = p.Pid;
                s.Process = p.Name;
                s.Parent = ParentName(all, p.Ppid);
                Match m = UserRe.Match(p.Cmd);
                if (m.Success) s.Nick = m.Groups[1].Value;
                m = UuidRe.Match(p.Cmd);
                if (m.Success) s.Uuid = m.Groups[1].Value.Replace("-", "").ToLowerInvariant();
                m = DirRe.Match(p.Cmd);
                if (m.Success) s.GameDir = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                m = VerRe.Match(p.Cmd);
                if (m.Success) s.Version = m.Groups[1].Value;
                res.Add(s);
            }
            return res;
        }

        // Procesy do przeszukania w pamieci: Minecraft (java) oraz znane launchery.
        public static List<ProcRow> MemoryTargets(List<ProcRow> all)
        {
            List<ProcRow> res = new List<ProcRow>();
            foreach (ProcRow p in all) if (IsMinecraftJava(p)) res.Add(p);
            int perName = 0;
            foreach (ProcRow p in all)
            {
                string low = p.Name.ToLowerInvariant();
                if (Array.IndexOf(LauncherNames, low) < 0) continue;
                if (low == "minecraft.exe") continue; // wersja Bedrock - nie ma tu kont Java
                if (perName++ > 12) break;
                res.Add(p);
            }
            return res;
        }

        public static string RunningLaunchers(List<ProcRow> all)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ProcRow p in all)
                if (Array.IndexOf(LauncherNames, p.Name.ToLowerInvariant()) >= 0) set.Add(p.Name);
            return string.Join(", ", set.ToArray());
        }
    }

    // ===================== Skan pamieci procesow =====================
    // Szuka w pamieci launcherow i javaw tych samych sladow, co mc_alts_detection:
    //   Feather:  "mcUsername":"NICK"
    //   Badlion:  Adding session: NICK
    //   Lunar:    [LC Accounts] Loaded content for [NICK]
    // oraz dodatkowo: "Setting user: NICK" i "--username NICK". Tekst ASCII i UTF-16.
    static class MemScan
    {
        class Marker
        {
            public string Label;
            public byte[] A, W;
        }

        static Marker M(string text, string label)
        {
            Marker m = new Marker();
            m.Label = label;
            m.A = Encoding.ASCII.GetBytes(text);
            m.W = Encoding.Unicode.GetBytes(text);
            return m;
        }

        static readonly Marker[] Markers = new Marker[]
        {
            M("\"mcUsername\":\"", "Feather"),
            M("\"mcUsername\": \"", "Feather"),
            M("Adding session: ", "Badlion"),
            M("[LC Accounts] Loaded content for [", "Lunar"),
            M("Setting user: ", "game session"),
            M("--username ", "launch arguments")
        };

        const int ChunkSize = 8 * 1024 * 1024;
        const int Overlap = 1024;

        static bool Matches(byte[] buf, int pos, int len, byte[] pat)
        {
            if (pos + pat.Length > len) return false;
            for (int j = 1; j < pat.Length; j++) if (buf[pos + j] != pat[j]) return false;
            return true;
        }

        static string ReadName(byte[] buf, int pos, int len, int stride)
        {
            StringBuilder sb = new StringBuilder();
            int i = pos;
            while (i < len && sb.Length < 18)
            {
                byte c = buf[i];
                if (stride == 2 && (i + 1 >= len || buf[i + 1] != 0)) break;
                bool ok = (c >= (byte)'0' && c <= (byte)'9') || (c >= (byte)'a' && c <= (byte)'z') || (c >= (byte)'A' && c <= (byte)'Z') || c == (byte)'_';
                if (!ok) break;
                sb.Append((char)c);
                i += stride;
            }
            if (i >= len) return null; // nick siegal poza bufor - wyłapie go kolejny kawalek (nakladka)
            if (sb.Length < 3 || sb.Length > 16) return null;
            return sb.ToString();
        }

        static void ScanChunk(byte[] buf, int len, Dictionary<string, HashSet<string>> found)
        {
            for (int i = 0; i < len; i++)
            {
                byte b = buf[i];
                if (b != (byte)'"' && b != (byte)'A' && b != (byte)'[' && b != (byte)'S' && b != (byte)'-') continue;
                for (int k = 0; k < Markers.Length; k++)
                {
                    Marker m = Markers[k];
                    if (m.A[0] != b) continue;
                    if (Matches(buf, i, len, m.A))
                    {
                        string n = ReadName(buf, i + m.A.Length, len, 1);
                        if (n != null) Add(found, n, m.Label);
                    }
                    if (i + 1 < len && buf[i + 1] == 0 && Matches(buf, i, len, m.W))
                    {
                        string n2 = ReadName(buf, i + m.W.Length, len, 2);
                        if (n2 != null) Add(found, n2, m.Label);
                    }
                }
            }
        }

        static void Add(Dictionary<string, HashSet<string>> d, string nick, string label)
        {
            HashSet<string> s;
            if (!d.TryGetValue(nick, out s)) { s = new HashSet<string>(); d[nick] = s; }
            s.Add(label);
        }

        static bool Readable(Win32Api.MEMORY_BASIC_INFORMATION mbi)
        {
            if (mbi.State != 0x1000) return false;          // MEM_COMMIT
            if (mbi.Type != 0x20000) return false;          // MEM_PRIVATE (sterta, nie pliki z dysku)
            if ((mbi.Protect & 0x100) != 0) return false;   // PAGE_GUARD
            return (mbi.Protect & (0x02 | 0x04 | 0x08 | 0x40 | 0x80)) != 0;
        }

        // nick -> zbior etykiet ("Feather", "Lunar", ...)
        public static Dictionary<string, HashSet<string>> ScanProcess(int pid, long maxBytes, Stopwatch clock, long deadlineMs)
        {
            Dictionary<string, HashSet<string>> found = new Dictionary<string, HashSet<string>>();
            IntPtr h = Win32Api.OpenProcess(Win32Api.PROCESS_VM_READ | Win32Api.PROCESS_QUERY_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return found;
            try
            {
                int mbiSize = Marshal.SizeOf(typeof(Win32Api.MEMORY_BASIC_INFORMATION));
                byte[] buf = new byte[ChunkSize + Overlap];
                long addr = 0, total = 0;
                while (addr < 0x7FFFFFFFFFFFL)
                {
                    if (clock.ElapsedMilliseconds > deadlineMs || total > maxBytes) break;
                    Win32Api.MEMORY_BASIC_INFORMATION mbi;
                    UIntPtr q = Win32Api.VirtualQueryEx(h, new IntPtr(addr), out mbi, new UIntPtr((uint)mbiSize));
                    if (q == UIntPtr.Zero) break;
                    long size = (long)mbi.RegionSize.ToUInt64();
                    long baseAddr = mbi.BaseAddress.ToInt64();
                    if (size <= 0) break;
                    if (Readable(mbi))
                    {
                        for (long off = 0; off < size; off += ChunkSize)
                        {
                            if (clock.ElapsedMilliseconds > deadlineMs) break;
                            int want = (int)Math.Min((long)ChunkSize + Overlap, size - off);
                            IntPtr read;
                            Win32Api.ReadProcessMemory(h, new IntPtr(baseAddr + off), buf, new IntPtr(want), out read);
                            int n = (int)read.ToInt64();
                            if (n < 8) continue;
                            total += n;
                            ScanChunk(buf, n, found);
                        }
                    }
                    long next = baseAddr + size;
                    if (next <= addr) break;
                    addr = next;
                }
            }
            catch (Exception) { }
            finally { Win32Api.CloseHandle(h); }
            return found;
        }
    }

    // ===================== Menedzery altow, foldery cheatow =====================
    static class AltFiles
    {
        static readonly string[] CheatDirs = new string[]
        {
            "meteor-client", "wurst", "LiquidBounce", "LiquidBounce-1.8", "Impact", "Aristois", "Future", "Rise",
            "Vape", "Sigma", "Novoline", "Astolfo", "Huzuni", "rusherhack", "Konas", "ThunderHack", "Phobos",
            "SalHack", "FDPClient", "Tenacity", "Entropy", "Slinky", "Raven", "Drip", "Exhibition", "Moon"
        };

        static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "assets", "libraries", "versions", "logs", "saves", "resourcepacks", "shaderpacks", "mods", "config",
            "crash-reports", "screenshots", "runtime", "webcache", "webcache2", "bin", "cache", "backups"
        };

        static readonly Regex AltFileRe = new Regex(@"^(alts?|accounts?|alt[-_ ]?manager|alt[-_ ]?list|altlist)[^\\/]*\.(json|txt|nbt|dat)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex NickRe = new Regex(@"^[A-Za-z0-9_]{3,16}\z", RegexOptions.Compiled);
        static readonly Regex LineRe = new Regex(@"^\s*([A-Za-z0-9_]{3,16})\s*(?::.*)?$", RegexOptions.Compiled);

        class Cand { public string Label, Path; }

        static void AddCand(List<Cand> l, HashSet<string> seen, string label, string path)
        {
            if (seen.Add(path.ToLowerInvariant())) l.Add(new Cand { Label = label, Path = path });
        }

        static List<Cand> Candidates(List<TraceHit> traces)
        {
            List<Cand> l = new List<Cand>();
            HashSet<string> seen = new HashSet<string>();
            string mc = Path.Combine(Scanner.AppData(), ".minecraft");
            AddCand(l, seen, "Meteor alt manager", Path.Combine(mc, "meteor-client", "accounts.nbt"));
            AddCand(l, seen, "Wurst alt manager", Path.Combine(mc, "wurst", "alts.json"));
            AddCand(l, seen, "LiquidBounce alt manager", Path.Combine(mc, "LiquidBounce", "accounts.json"));
            AddCand(l, seen, "LiquidBounce alt manager", Path.Combine(mc, "LiquidBounce-1.8", "accounts.json"));
            AddCand(l, seen, "Essential accounts", Path.Combine(mc, "essential", "microsoft_accounts.json"));
            AddCand(l, seen, "Essential accounts", Path.Combine(mc, "essential", "mojang_accounts.json"));
            if (!Directory.Exists(mc)) return l;

            try
            {
                foreach (string f in Directory.GetFiles(mc))
                    if (AltFileRe.IsMatch(Path.GetFileName(f))) AddCand(l, seen, "Alt list", f);
            }
            catch (Exception) { }
            try
            {
                foreach (string d in Directory.GetDirectories(mc))
                {
                    string dn = Path.GetFileName(d);
                    if (SkipDirs.Contains(dn)) continue;
                    foreach (string cd in CheatDirs)
                    {
                        if (!dn.Equals(cd, StringComparison.OrdinalIgnoreCase)) continue;
                        traces.Add(new TraceHit("cheat", 1, "Cheat client folder: " + dn, d));
                        break;
                    }
                    try
                    {
                        foreach (string f in Directory.GetFiles(d))
                            if (AltFileRe.IsMatch(Path.GetFileName(f))) AddCand(l, seen, "Alt list (" + dn + ")", f);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return l;
        }

        // Pary (nazwa, UUID) z NBT: szuka tagow tekstowych o danym kluczu i czyta ich wartosc.
        static List<string> NbtStrings(byte[] data, string key)
        {
            List<string> res = new List<string>();
            byte[] k = Encoding.UTF8.GetBytes(key);
            for (int i = 0; i + 3 + k.Length < data.Length; i++)
            {
                if (data[i] != 8) continue; // typ TAG_String
                int klen = (data[i + 1] << 8) | data[i + 2];
                if (klen != k.Length) continue;
                bool ok = true;
                for (int j = 0; j < k.Length; j++) if (data[i + 3 + j] != k[j]) { ok = false; break; }
                if (!ok) continue;
                int p = i + 3 + k.Length;
                if (p + 2 > data.Length) continue;
                int vlen = (data[p] << 8) | data[p + 1];
                if (vlen <= 0 || vlen > 64 || p + 2 + vlen > data.Length) continue;
                res.Add(Encoding.UTF8.GetString(data, p + 2, vlen));
            }
            return res;
        }

        static byte[] ReadBytes(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                byte[] d = ms.ToArray();
                if (d.Length > 2 && d[0] == 0x1F && d[1] == 0x8B)
                {
                    using (MemoryStream src = new MemoryStream(d))
                    using (GZipStream gz = new GZipStream(src, CompressionMode.Decompress))
                    using (MemoryStream outp = new MemoryStream())
                    {
                        gz.CopyTo(outp);
                        return outp.ToArray();
                    }
                }
                return d;
            }
        }

        public static List<NameHit> Collect(List<TraceHit> traces)
        {
            List<NameHit> hits = new List<NameHit>();
            foreach (Cand c in Candidates(traces))
            {
                if (!File.Exists(c.Path)) continue;
                try
                {
                    FileInfo fi = new FileInfo(c.Path);
                    if (fi.Length > 16L * 1024 * 1024 || fi.Length == 0) continue;
                    string ext = Path.GetExtension(c.Path).ToLowerInvariant();
                    List<NameHit> local = new List<NameHit>();
                    if (ext == ".json")
                    {
                        object data = Scanner.Json().DeserializeObject(Scanner.ReadTextShared(c.Path));
                        HashSet<string> names = new HashSet<string>(), uuids = new HashSet<string>();
                        List<string[]> pairs = new List<string[]>();
                        Scanner.Walk(data, names, uuids, pairs);
                        foreach (string n in names) local.Add(new NameHit { Nick = n, Source = c.Label });
                    }
                    else if (ext == ".nbt" || ext == ".dat")
                    {
                        byte[] d = ReadBytes(c.Path);
                        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (string key in new string[] { "username", "name" })
                            foreach (string v in NbtStrings(d, key))
                                if (NickRe.IsMatch(v) && seen.Add(v)) local.Add(new NameHit { Nick = v, Source = c.Label });
                    }
                    else
                    {
                        // zwykla lista: "nick" albo "nick:haslo" - haslo jest ignorowane i nigdzie nie trafia
                        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (string line in File.ReadAllLines(c.Path))
                        {
                            Match m = LineRe.Match(line);
                            if (m.Success && seen.Add(m.Groups[1].Value)) local.Add(new NameHit { Nick = m.Groups[1].Value, Source = c.Label });
                        }
                    }
                    if (local.Count > 0)
                    {
                        hits.AddRange(local);
                        traces.Add(new TraceHit("altmanager", 1, c.Label + ": " + local.Count + (local.Count == 1 ? " name" : " names"), c.Path));
                    }
                }
                catch (Exception) { }
            }
            return hits;
        }
    }

    // ===================== Slady systemowe (bypassy, czyszczenie, Prefetch) =====================
    static class SysTraces
    {
        static string WinDir()
        {
            string w = Environment.GetEnvironmentVariable("SystemRoot");
            return string.IsNullOrEmpty(w) ? @"C:\Windows" : w;
        }

        public static void Run(List<TraceHit> t)
        {
            try { KnownBypassFiles(t); } catch (Exception) { }
            try { VolumeFolderMounts(t); } catch (Exception) { }
            try { ClearedLogs(t); } catch (Exception) { }
            try { Prefetch(t); } catch (Exception) { }
        }

        // msadres.dll - plik znanego bypassu (z mc_alts_detection)
        static void KnownBypassFiles(List<TraceHit> t)
        {
            string w = WinDir();
            string[] files = new string[] { Path.Combine(w, "SysWOW64", "msadres.dll"), Path.Combine(w, "System32", "msadres.dll") };
            foreach (string f in files)
                if (File.Exists(f)) t.Add(new TraceHit("bypass", 2, "Known bypass file: msadres.dll", f));
        }

        static bool IsDriveRoot(string p)
        {
            return p.Length == 3 && p[1] == ':' && p[2] == '\\' && char.IsLetter(p[0]);
        }

        // Wolumen zamontowany w folderze (a nie jako litera dysku) - technika utrudniajaca czytanie USN Journal
        static void VolumeFolderMounts(List<TraceHit> t)
        {
            StringBuilder vol = new StringBuilder(260);
            IntPtr h = Win32Api.FindFirstVolumeW(vol, 260);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return;
            try
            {
                do
                {
                    string v = vol.ToString();
                    if (!v.EndsWith("\\")) v += "\\";
                    char[] buf = new char[4096];
                    uint ret;
                    if (!Win32Api.GetVolumePathNamesForVolumeNameW(v, buf, (uint)buf.Length, out ret)) continue;
                    int i = 0;
                    while (i < buf.Length && buf[i] != '\0')
                    {
                        int j = i;
                        while (j < buf.Length && buf[j] != '\0') j++;
                        string path = new string(buf, i, j - i);
                        if (path.Length > 0 && !IsDriveRoot(path))
                            t.Add(new TraceHit("bypass", 1, "Volume mounted as a folder", path + "  (technique used to bypass USN Journal checks)"));
                        i = j + 1;
                    }
                } while (Win32Api.FindNextVolumeW(h, vol, 260));
            }
            finally { Win32Api.FindVolumeClose(h); }
        }

        // Wyczyszczony dziennik zdarzen (Security 1102, System 104) - typowy slad zacierania
        static void ClearedLogs(List<TraceHit> t)
        {
            CheckLog("Security", "*[System[(EventID=1102)]]", "Security event log was cleared", t);
            CheckLog("System", "*[System[Provider[@Name='Microsoft-Windows-Eventlog'] and (EventID=104)]]", "System event log was cleared", t);
        }

        static void CheckLog(string log, string xpath, string title, List<TraceHit> t)
        {
            try
            {
                EventLogQuery q = new EventLogQuery(log, PathType.LogName, xpath);
                q.ReverseDirection = true;
                using (EventLogReader r = new EventLogReader(q))
                {
                    int n = 0;
                    EventRecord e = r.ReadEvent();
                    while (e != null && n < 3)
                    {
                        string when = e.TimeCreated.HasValue ? e.TimeCreated.Value.ToString("yyyy-MM-dd HH:mm") : "?";
                        e.Dispose();
                        t.Add(new TraceHit("tamper", 1, title, when + "  (can also be routine maintenance)"));
                        n++;
                        e = r.ReadEvent();
                    }
                    if (e != null) e.Dispose();
                }
            }
            catch (Exception) { }
        }

        static readonly string[] PrefetchKeys = new string[]
        {
            "JAVAW", "JAVA.EXE", "LUNAR", "FEATHER", "BADLION", "PRISM", "MULTIMC", "POLYMC", "TLAUNCHER", "SKLAUNCHER",
            "MINECRAFT", "CURSEFORGE", "MODRINTH", "ATLAUNCHER", "GDLAUNCHER", "LABYMOD", "VAPE", "METEOR"
        };

        // Prefetch: kiedy ostatnio uruchamiano launchery - takze te, ktore juz odinstalowano
        static void Prefetch(List<TraceHit> t)
        {
            bool disabled = false;
            try
            {
                using (RegistryKey bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = bk.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters"))
                {
                    object v = k == null ? null : k.GetValue("EnablePrefetcher");
                    if (v is int && (int)v == 0)
                    {
                        disabled = true;
                        t.Add(new TraceHit("tamper", 1, "Prefetch is disabled", "EnablePrefetcher = 0 - Windows does not record program runs"));
                    }
                }
            }
            catch (Exception) { }

            string dir = Path.Combine(WinDir(), "Prefetch");
            if (!Directory.Exists(dir)) return;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.pf"); } catch (Exception) { return; }
            if (files.Length == 0)
            {
                if (!disabled) t.Add(new TraceHit("tamper", 1, "Prefetch folder is empty", dir + "  (may have been wiped)"));
                return;
            }
            List<KeyValuePair<DateTime, string>> list = new List<KeyValuePair<DateTime, string>>();
            foreach (string f in files)
            {
                string name = Path.GetFileName(f).ToUpperInvariant();
                bool hit = false;
                foreach (string k in PrefetchKeys) if (name.Contains(k)) { hit = true; break; }
                if (!hit) continue;
                DateTime w;
                try { w = File.GetLastWriteTime(f); } catch (Exception) { continue; }
                list.Add(new KeyValuePair<DateTime, string>(w, name));
            }
            foreach (KeyValuePair<DateTime, string> kv in list.OrderByDescending(x => x.Key).Take(40))
            {
                string n = kv.Value.Substring(0, kv.Value.Length - 3); // bez ".PF"
                int dash = n.LastIndexOf('-');
                string exe = dash > 0 ? n.Substring(0, dash) : n;
                string hash = dash > 0 ? n.Substring(dash + 1) : "";
                t.Add(new TraceHit("executed", 0, exe, "last run " + kv.Key.ToString("yyyy-MM-dd HH:mm") + (hash.Length > 0 ? "  ·  " + hash : "")));
            }
        }

        // ---- USN Journal: kiedy dziennik zostal utworzony (ID dziennika to znacznik czasu FILETIME) ----
        public static void JournalCreation(string drive, List<TraceHit> t)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("fsutil", "usn queryjournal " + drive);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                string text;
                using (Process p = Process.Start(psi))
                {
                    text = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                }
                Match m = Regex.Match(text, "0x[0-9a-fA-F]{8,16}");
                if (!m.Success) return;
                ulong id = Convert.ToUInt64(m.Value.Substring(2), 16);
                if (id > (ulong)long.MaxValue) return;
                DateTime created = DateTime.FromFileTime((long)id);
                if (created.Year < 2005 || created > DateTime.Now.AddDays(1)) return;

                DateTime? install = null;
                using (RegistryKey bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    object v = k == null ? null : k.GetValue("InstallDate");
                    if (v is int) install = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds((int)v).ToLocalTime();
                }
                if (install.HasValue && created > install.Value.AddDays(2) && created > DateTime.Now.AddDays(-120))
                {
                    t.Add(new TraceHit("tamper", 1, "USN Journal was created recently (" + drive + ")",
                        "journal created " + created.ToString("yyyy-MM-dd HH:mm") + ", Windows installed " + install.Value.ToString("yyyy-MM-dd")
                        + "  (it may have been deleted and recreated; Windows upgrades can also do this)"));
                }
            }
            catch (Exception) { }
        }
    }

    // ===================== Pomocnicze: UUID offline, data konta Discord =====================
    static class Ids
    {
        // UUID gracza bez licencji (tryb offline): MD5("OfflinePlayer:" + nick), wersja 3.
        public static string OfflineUuid(string nick)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes("OfflinePlayer:" + nick));
                h[6] = (byte)((h[6] & 0x0F) | 0x30);
                h[8] = (byte)((h[8] & 0x3F) | 0x80);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // Data utworzenia konta Discord wynika z samego ID (snowflake).
        public static string SnowflakeDate(string id)
        {
            ulong n;
            if (!ulong.TryParse(id, out n)) return "";
            try
            {
                long ms = (long)(n >> 22) + 1420070400000L;
                return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToString("yyyy-MM-dd");
            }
            catch (Exception) { return ""; }
        }
    }
}
