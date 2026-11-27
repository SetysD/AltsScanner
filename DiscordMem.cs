using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AltScan
{
    // Konta Discorda z pamieci dzialajacych procesow (Discord, Vesktop... i przegladarki) oraz z plikow cache.
    // Szukamy tylko obiektu uzytkownika: "id" + "username" + "avatar". Maili, tokenow i telefonow nie czytamy
    // (pole "mfa_enabled" sluzy wylacznie do rozpoznania, ze obiekt jest wlasnym kontem, a nie znajomym).
    static class DiscordMem
    {
        static readonly Regex UserRe = new Regex(
            "\"id\"\\s*:\\s*\"(\\d{17,20})\"\\s*,\\s*\"username\"\\s*:\\s*\"([^\"\\\\]{1,64})\"(?:\\s*,\\s*\"avatar\"\\s*:\\s*(?:\"([A-Za-z0-9_]{16,40})\"|null))?",
            RegexOptions.Compiled);

        static readonly byte[] MfaA = Encoding.ASCII.GetBytes("\"mfa_enabled\"");
        static readonly byte[] MfaW = Encoding.Unicode.GetBytes("\"mfa_enabled\"");
        static readonly byte[] MultiA = Encoding.ASCII.GetBytes("MultiAccountStore");
        static readonly byte[] MultiW = Encoding.Unicode.GetBytes("MultiAccountStore");

        const int Back = 4000;      // ile bajtow przed "mfa_enabled" szukamy poczatku obiektu uzytkownika
        const int Fwd = 24000;      // ile bajtow po "MultiAccountStore"
        const int ChunkSize = 8 * 1024 * 1024;

        public delegate void Found(string id, string username, string avatar);

        static bool Match(byte[] buf, int pos, int len, byte[] pat)
        {
            if (pos + pat.Length > len) return false;
            for (int j = 1; j < pat.Length; j++) if (buf[pos + j] != pat[j]) return false;
            return true;
        }

        // tekst bez bajtow zerowych - dzieki temu UTF-16 (ASCII) wyglada jak zwykly tekst
        static string Strip(byte[] buf, int start, int count)
        {
            if (start < 0) { count += start; start = 0; }
            if (count <= 0) return "";
            StringBuilder sb = new StringBuilder(count);
            int end = start + count;
            for (int i = start; i < end; i++) if (buf[i] != 0) sb.Append((char)buf[i]);
            return sb.ToString();
        }

        // Przeszukuje bufor; przetwarza trafienia zaczynajace sie w [lo, hi).
        public static void ScanBuffer(byte[] buf, int len, int lo, int hi, Found cb)
        {
            if (hi > len) hi = len;
            for (int i = lo; i < hi; i++)
            {
                byte b = buf[i];
                if (b == (byte)'"')
                {
                    if (Match(buf, i, len, MfaA)) Self(buf, i, cb);
                    else if (i + 1 < len && buf[i + 1] == 0 && Match(buf, i, len, MfaW)) Self(buf, i, cb);
                }
                else if (b == (byte)'M')
                {
                    if (Match(buf, i, len, MultiA)) Multi(buf, len, i + MultiA.Length, cb);
                    else if (i + 1 < len && buf[i + 1] == 0 && Match(buf, i, len, MultiW)) Multi(buf, len, i + MultiW.Length, cb);
                }
            }
        }

        // Obiekt zalogowanego uzytkownika: ostatnia para id+username tuz przed "mfa_enabled".
        static void Self(byte[] buf, int pos, Found cb)
        {
            int st = Math.Max(0, pos - Back);
            string text = Strip(buf, st, pos - st);
            Match last = null;
            foreach (Match m in UserRe.Matches(text)) last = m;
            if (last != null) cb(last.Groups[1].Value, last.Groups[2].Value, last.Groups[3].Success ? last.Groups[3].Value : "");
        }

        // Lista kont z przelacznika: wszystkie pary id+username zaraz po kluczu, jesli widac "users".
        static void Multi(byte[] buf, int len, int after, Found cb)
        {
            if (after >= len) return;
            string text = Strip(buf, after, Math.Min(Fwd, len - after));
            int u = text.IndexOf("\"users\"", StringComparison.Ordinal);
            if (u < 0 || u > 300) return;
            foreach (Match m in UserRe.Matches(text.Substring(u)))
                cb(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Success ? m.Groups[3].Value : "");
        }

        // ---- pamiec procesow ----
        static bool Readable(Win32Api.MEMORY_BASIC_INFORMATION mbi)
        {
            if (mbi.State != 0x1000) return false;          // MEM_COMMIT
            if (mbi.Type != 0x20000) return false;          // MEM_PRIVATE
            if ((mbi.Protect & 0x100) != 0) return false;   // PAGE_GUARD
            return (mbi.Protect & (0x02 | 0x04 | 0x08 | 0x40 | 0x80)) != 0;
        }

        static long ScanProcess(int pid, long maxBytes, Stopwatch clock, long deadlineMs, Found cb)
        {
            long total = 0;
            IntPtr h = Win32Api.OpenProcess(Win32Api.PROCESS_VM_READ | Win32Api.PROCESS_QUERY_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return -1;
            try
            {
                int mbiSize = Marshal.SizeOf(typeof(Win32Api.MEMORY_BASIC_INFORMATION));
                byte[] buf = new byte[ChunkSize + Fwd + Back];
                long addr = 0;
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
                            long start = off == 0 ? 0 : Math.Max(0, off - Back);   // kawalek zaczyna sie troche wczesniej (kontekst wstecz)
                            int want = (int)Math.Min((long)buf.Length, size - start);
                            IntPtr read;
                            Win32Api.ReadProcessMemory(h, new IntPtr(baseAddr + start), buf, new IntPtr(want), out read);
                            int n = (int)read.ToInt64();
                            if (n < 16) continue;
                            total += n;
                            int lo = (int)(off - start);
                            bool last = off + ChunkSize >= size;
                            int hi = last ? n : lo + ChunkSize;
                            ScanBuffer(buf, n, lo, hi, cb);
                        }
                    }
                    long next = baseAddr + size;
                    if (next <= addr) break;
                    addr = next;
                }
            }
            catch (Exception) { }
            finally { Win32Api.CloseHandle(h); }
            return total;
        }

        static readonly string[] ClientProcs = new string[]
        {
            "Discord", "DiscordCanary", "DiscordPTB", "DiscordDevelopment", "Vesktop", "Legcord", "ArmCord", "WebCord", "Lightcord", "Dorion"
        };
        static readonly string[][] BrowserProcs = new string[][]
        {
            new string[] { "chrome", "Chrome" }, new string[] { "msedge", "Edge" }, new string[] { "brave", "Brave" },
            new string[] { "vivaldi", "Vivaldi" }, new string[] { "opera", "Opera" }, new string[] { "browser", "Yandex" },
            new string[] { "chromium", "Chromium" }
        };

        public class Report { public int Procs, Denied; }

        // Skanuje dzialajace klienty Discorda, potem przegladarki. cb(label, id, username, avatar).
        public static Report ScanRunning(Action<string, string, string, string> cb, long deadlineMs)
        {
            Report rep = new Report();
            Stopwatch clock = Stopwatch.StartNew();
            string[][] groups = new string[ClientProcs.Length + BrowserProcs.Length][];
            for (int i = 0; i < ClientProcs.Length; i++) groups[i] = new string[] { ClientProcs[i], ClientProcs[i], "c" };
            for (int i = 0; i < BrowserProcs.Length; i++) groups[ClientProcs.Length + i] = new string[] { BrowserProcs[i][0], BrowserProcs[i][1], "b" };
            foreach (string[] g in groups)
            {
                Process[] ps;
                try { ps = Process.GetProcessesByName(g[0]); } catch (Exception) { continue; }
                foreach (Process p in ps)
                {
                    if (clock.ElapsedMilliseconds > deadlineMs) break;
                    try
                    {
                        string label = "memory: " + g[1];
                        long got = ScanProcess(p.Id, g[2] == "c" ? 2048L * 1024 * 1024 : 512L * 1024 * 1024, clock, deadlineMs,
                            delegate (string id, string un, string av) { cb(label, id, un, av); });
                        if (got < 0) rep.Denied++; else rep.Procs++;
                    }
                    catch (Exception) { }
                    finally { p.Dispose(); }
                }
            }
            return rep;
        }
    }
}
