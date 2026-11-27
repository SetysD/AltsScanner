using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace AltScan
{
    // Buduje ładny, samodzielny raport HTML (jeden plik, bez internetu) z wyniku skanu.
    static class ReportBuilder
    {
        const string LogoPath = "M421,169 L239.8,243.5 L187.8,343.5 L284.8,344.5 L324.8,320 L322.8,315.2 L245.5,315.2 L243,311 L265,272.5 L365.2,226.8 Z M421,271.8 L321.2,270.5 L278.5,299.2 L360.2,299.5 L365.2,303 L342.2,343 L243.5,388.5 L191.8,445 L367.8,371 Z";

        // akcent i poświata jak w aplikacji: 0 generic (pomarańcz), 1 minecraft (zieleń), 2 discord (niebieski)
        static readonly string[] Accent = { "#FFBE80", "#9DEB84", "#9DB2FF" };
        static readonly string[] Glow = { "rgba(194,122,56,.34)", "rgba(79,160,68,.32)", "rgba(84,105,214,.34)" };

        static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        public static string Build(ScanResult r, int mode, string modeName, DateTime when)
        {
            if (mode < 0 || mode > 2) mode = 0;
            bool dc = mode == 2, mc = mode == 1;
            bool histOn = r.HistoryEnabled && r.HistoryWarning == null;
            int gone = histOn ? r.HistoryPast.Count : 0;
            int strong = r.Traces.Count(t => t.Level >= 2);
            int hints = r.Traces.Count(t => t.Level == 1);
            int traceCount = r.UsnHits.Count + r.Traces.Count(t => t.Level >= 1);
            Account hit = r.Accounts.FirstOrDefault(a => a.Match != null);
            string stamp = when.ToString("yyyy-MM-dd HH:mm:ss");

            StringBuilder sb = new StringBuilder(64 * 1024);
            sb.Append("<!doctype html>\n<html lang='en' style='--accent:").Append(Accent[mode]).Append(";--glow:").Append(Glow[mode]).Append("'>\n<head>\n");
            sb.Append("<meta charset='utf-8'>\n<meta name='viewport' content='width=device-width,initial-scale=1'>\n");
            sb.Append("<title>AltScan report - ").Append(E(modeName)).Append("</title>\n<style>\n");
            sb.Append("@font-face{font-family:'Montserrat';font-weight:400;font-style:normal;src:url(data:font/woff;base64,").Append(ReportFonts.Regular).Append(") format('woff')}\n");
            sb.Append("@font-face{font-family:'Montserrat';font-weight:700;font-style:normal;src:url(data:font/woff;base64,").Append(ReportFonts.Bold).Append(") format('woff')}\n");
            sb.Append(Css);
            sb.Append("\n</style>\n</head>\n<body>\n<div class='bgglow'></div>\n<main class='wrap'>\n");

            // ---- naglowek ----
            sb.Append("<header class='top'>\n");
            sb.Append("<div class='brand'><svg viewBox='170 150 270 310' width='24' height='28' aria-hidden='true'><path fill='#fff' d='").Append(LogoPath).Append("'/></svg></div>\n");
            sb.Append("<div class='title'><h1>Scan report</h1><p>").Append(E(modeName)).Append("  &middot;  ").Append(E(stamp)).Append("</p></div>\n");
            sb.Append("<button class='btn' onclick='window.print()'>Print / save as PDF</button>\n");
            sb.Append("</header>\n");

            // ---- werdykt ----
            string tone, vTitle, vText;
            if (hit != null)
            {
                tone = "alert";
                vTitle = "Matches the given nickname";
                vText = hit.Nick + " (" + (hit.Match == "exact" ? "exact match" : "similar to " + (hit.Targets.Count > 0 ? hit.Targets[0] : "the given nickname")) + ").";
                if (strong > 0) vText += " Bypass indicators found: " + strong + ".";
            }
            else if (strong > 0)
            {
                tone = "alert";
                vTitle = "Bypass indicators found";
                vText = strong + (strong == 1 ? " strong signal" : " strong signals") + " in the Traces section.";
            }
            else if (hints > 0 || gone > 0)
            {
                tone = "warn";
                vTitle = "A few hints to review";
                vText = (hints > 0 ? hints + (hints == 1 ? " hint" : " hints") + " in Traces. " : "") + (gone > 0 ? gone + " item(s) went missing since the last scan." : "");
            }
            else
            {
                tone = "ok";
                vTitle = "No strong indicators";
                vText = "Nothing suspicious stood out in this scan.";
            }
            sb.Append("<section class='verdict v-").Append(tone).Append("'><span class='dot'></span><div><b>").Append(E(vTitle)).Append("</b><span>").Append(E(vText.Trim())).Append("</span></div></section>\n");

            // ---- liczby ----
            sb.Append("<section class='stats'>\n");
            if (!dc) Stat(sb, r.Accounts.Count.ToString(), "Minecraft accounts", hit != null ? "hit" : "");
            if (!mc) Stat(sb, r.Discord.Count.ToString(), "Discord IDs", "");
            if (!dc && histOn) Stat(sb, gone.ToString(), "Missing since last scan", gone > 0 ? "warn" : "");
            if (!dc) Stat(sb, traceCount.ToString(), "Traces and USN hits", strong > 0 ? "hit" : (hints > 0 ? "warn" : ""));
            sb.Append("</section>\n");

            // ---- zakladki ----
            List<string[]> tabs = new List<string[]>(); // id, label, count
            StringBuilder panels = new StringBuilder();

            if (!dc)
            {
                tabs.Add(new[] { "accounts", "Accounts", r.Accounts.Count.ToString() });
                StringBuilder p = new StringBuilder();
                if (r.Accounts.Count == 0) p.Append("<div class='empty'>No accounts found in known launchers and logs.</div>");
                foreach (Account a in r.Accounts) AccountRow(p, a);
                if (r.OldNicksHidden.Count > 0)
                    p.Append("<div class='note'>Hidden ").Append(r.OldNicksHidden.Count).Append(" account(s) that were only old nicknames of premium accounts: ").Append(E(string.Join(", ", r.OldNicksHidden.ToArray()))).Append(".</div>");
                if (r.Unresolved.Count > 0)
                {
                    p.Append("<div class='sec'>UUIDs without a resolved nickname</div>");
                    foreach (UnresolvedUuid u in r.Unresolved)
                    {
                        p.Append("<div class='row' data-q='").Append(E(u.Uuid.ToLowerInvariant())).Append("'><div class='main'>");
                        p.Append("<div class='mono copy' data-copy='").Append(E(u.Uuid)).Append("' title='Click to copy'>").Append(E(u.Uuid)).Append("</div>");
                        p.Append("<div class='meta'>").Append(E(string.Join(", ", u.Sources.ToArray()))).Append("</div></div></div>");
                    }
                }
                if (!string.IsNullOrEmpty(r.MojangNote)) p.Append("<div class='note warn'>").Append(E(r.MojangNote)).Append("</div>");
                Panel(panels, "accounts", p.ToString());
            }

            if (!mc)
            {
                tabs.Add(new[] { "discord", "Discord accounts", r.Discord.Count.ToString() });
                StringBuilder p = new StringBuilder();
                if (r.Discord.Count == 0) p.Append("<div class='empty'>").Append(E(string.IsNullOrEmpty(r.DiscordNote) ? "No Discord data found, or the check is disabled." : r.DiscordNote)).Append("</div>");
                else if (!string.IsNullOrEmpty(r.DiscordNote)) p.Append("<div class='note warn'>").Append(E(r.DiscordNote)).Append("</div>");
                foreach (string[] d in r.Discord)
                {
                    string id = d.Length > 1 ? d[1] : "";
                    string user = d.Length > 2 ? d[2] : "";
                    string made = d.Length > 4 ? d[4] : "";
                    string src = d.Length > 0 ? d[0] : "";
                    string shown = user.Length > 0 ? user : id;
                    p.Append("<div class='row' data-q='").Append(E((shown + " " + id + " " + src).ToLowerInvariant())).Append("'>");
                    p.Append("<div class='av'>").Append(E(Initial(shown))).Append("</div><div class='main'>");
                    p.Append("<div class='name'>").Append(E(shown)).Append("</div>");
                    p.Append("<div class='meta'>").Append(E(src));
                    if (made.Length > 0) p.Append("  &middot;  created ").Append(E(made));
                    p.Append("</div>");
                    p.Append("<div class='mono copy' data-copy='").Append(E(id)).Append("' title='Click to copy'>ID ").Append(E(id)).Append("</div>");
                    p.Append("</div></div>");
                }
                Panel(panels, "discord", p.ToString());
            }

            if (!dc)
            {
                tabs.Add(new[] { "history", "Computer history", gone.ToString() });
                StringBuilder p = new StringBuilder();
                if (!r.HistoryEnabled) p.Append("<div class='empty'>Computer history is disabled.</div>");
                else if (r.HistoryWarning != null) p.Append("<div class='note warn'>").Append(E(r.HistoryWarning)).Append("</div>");
                else
                {
                    p.Append("<div class='note'>Visible now: ").Append(r.HistoryPresent.Count).Append(".</div>");
                    if (r.HistoryPast.Count == 0)
                        p.Append("<div class='empty'>Nothing went missing since previous scans. The first scan saves the baseline.</div>");
                    foreach (PastEntry e in r.HistoryPast)
                    {
                        string kind = e.Kind == "nick" ? "nick" : (e.Kind == "uuid" ? "UUID" : "Discord");
                        p.Append("<div class='row' data-q='").Append(E((e.Value + " " + kind).ToLowerInvariant())).Append("'><div class='main'>");
                        p.Append("<div class='name'>").Append(E(e.Value)).Append(" <span class='badge b-warn'>seen before</span> <span class='badge b-dim'>").Append(kind).Append("</span></div>");
                        p.Append("<div class='meta'>first seen ").Append(E(e.First)).Append("  &middot;  last seen ").Append(E(e.Last)).Append("</div>");
                        p.Append("</div></div>");
                    }
                    if (r.HistoryPast.Count > 0)
                        p.Append("<div class='note'>A missing account may mean deletion, but also routine cleanup or a reinstall. It is a hint, not proof.</div>");
                }
                Panel(panels, "history", p.ToString());
            }

            if (!dc)
            {
                tabs.Add(new[] { "traces", "Traces", traceCount.ToString() });
                StringBuilder p = new StringBuilder();
                TraceSection(p, r, "Bypass and tampering indicators", new[] { "bypass", "tamper" },
                    "Nothing suspicious found (known bypass files, folder-mounted volumes, cleared event logs, Prefetch).");
                TraceSection(p, r, "Alt managers and cheat clients", new[] { "altmanager", "cheat" },
                    "No alt manager files or known cheat client folders found.");
                TraceSection(p, r, "Running Minecraft sessions", new[] { "session" }, "No running Minecraft process found.");
                TraceSection(p, r, "Launchers and Minecraft recently run (Prefetch)", new[] { "executed" },
                    "No Prefetch entries found (or the folder is not readable).");
                p.Append("<div class='sec'>USN Journal</div>");
                if (!r.UsnEnabled) p.Append("<div class='empty'>Disabled.</div>");
                else if (r.UsnError != null) p.Append("<div class='note warn'>").Append(E(r.UsnError)).Append("</div>");
                else if (r.UsnHits.Count == 0) p.Append("<div class='empty'>No deleted or renamed Minecraft-related files.</div>");
                else
                {
                    foreach (string[] h in r.UsnHits)
                    {
                        string time = h.Length > 0 ? h[0] : "";
                        string file = h.Length > 1 ? h[1] : "";
                        string why = h.Length > 2 ? h[2] : "";
                        p.Append("<div class='row' data-q='").Append(E((file + " " + why).ToLowerInvariant())).Append("'><div class='main'>");
                        p.Append("<div class='mono'>").Append(E(file)).Append("</div>");
                        p.Append("<div class='meta'>").Append(E(time)).Append("  &middot;  ").Append(E(why)).Append("</div>");
                        p.Append("</div></div>");
                    }
                    p.Append("<div class='note'>A deleted file is not proof of guilt.</div>");
                }
                Panel(panels, "traces", p.ToString());
            }

            sb.Append("<nav class='bar'><div class='tabs'>");
            for (int i = 0; i < tabs.Count; i++)
                sb.Append("<button class='tab").Append(i == 0 ? " on" : "").Append("' data-t='").Append(tabs[i][0]).Append("'>").Append(E(tabs[i][1])).Append("<i>").Append(tabs[i][2]).Append("</i></button>");
            sb.Append("</div><input id='q' type='search' placeholder='Search in this tab' autocomplete='off'></nav>\n");

            string first = tabs.Count > 0 ? tabs[0][0] : "";
            sb.Append(panels.ToString().Replace("class='panel' id='p-" + first + "'", "class='panel on' id='p-" + first + "'"));

            sb.Append("<footer><p>These are hints for a moderator, not proof. The scan only reads files; it never deletes or changes anything and never reads tokens, passwords or emails.</p>");
            sb.Append("<p>Generated by AltScan  &middot;  ").Append(E(stamp)).Append("  &middot;  use only with the player&#39;s consent.</p></footer>\n");
            sb.Append("</main>\n<script>\n").Append(Js).Append("\n</script>\n</body>\n</html>\n");
            return sb.ToString();
        }

        // ---------- fragmenty ----------

        static string Initial(string s)
        {
            if (string.IsNullOrEmpty(s)) return "?";
            return s.Substring(0, 1).ToUpperInvariant();
        }

        static void Stat(StringBuilder sb, string num, string label, string tone)
        {
            sb.Append("<div class='stat ").Append(tone).Append("'><b>").Append(E(num)).Append("</b><span>").Append(E(label)).Append("</span></div>\n");
        }

        static void Panel(StringBuilder sb, string id, string inner)
        {
            sb.Append("<section class='panel' id='p-").Append(id).Append("'><div class='box'>").Append(inner).Append("</div></section>\n");
        }

        static void AccountRow(StringBuilder p, Account a)
        {
            string q = a.Nick + " " + a.Uuid + " " + string.Join(" ", a.Aliases.ToArray()) + " " + string.Join(" ", a.Sources.ToArray());
            p.Append("<div class='row").Append(a.Match != null ? " hit" : "").Append("' data-q='").Append(E(q.ToLowerInvariant())).Append("'>");
            p.Append("<div class='av'>").Append(E(Initial(a.Nick))).Append("</div><div class='main'>");

            p.Append("<div class='name'>").Append(E(a.Nick));
            if (a.Kind == "premium") p.Append(" <span class='badge b-ok'>premium</span>");
            else if (a.Kind == "offline") p.Append(" <span class='badge b-warn'>no license</span>");
            if (a.Match == "exact") p.Append(" <span class='badge b-hit'>exact match</span>");
            else if (a.Match != null)
            {
                string pct = a.Score > 0 ? " (" + (int)Math.Round(a.Score * 100) + "%)" : "";
                p.Append(" <span class='badge b-warn'>similar to ").Append(E(a.Targets.Count > 0 ? a.Targets[0] : "")).Append(E(pct)).Append("</span>");
            }
            p.Append("</div>");

            string meta = "Minecraft Java";
            if (a.Aliases.Count > 0) meta += "  ·  previously " + string.Join(", ", a.Aliases.ToArray());
            p.Append("<div class='meta'>").Append(E(meta)).Append("</div>");

            if (a.Uuid.Length > 0)
                p.Append("<div class='mono copy' data-copy='").Append(E(a.Uuid)).Append("' title='Click to copy'>UUID ").Append(E(a.Uuid)).Append("</div>");

            if (a.NameHistory.Count > 1)
            {
                p.Append("<details><summary>Name history (").Append(a.NameHistory.Count).Append(")</summary><ul>");
                for (int i = a.NameHistory.Count - 1; i >= 0; i--)
                {
                    string nm = a.NameHistory[i].Length > 0 ? a.NameHistory[i][0] : "";
                    string dt = a.NameHistory[i].Length > 1 ? a.NameHistory[i][1] : "";
                    p.Append("<li>").Append(E(nm));
                    if (dt.Length > 0) p.Append(" <em>").Append(E(dt)).Append("</em>");
                    p.Append("</li>");
                }
                p.Append("</ul></details>");
            }

            if (a.Sources.Count > 0)
            {
                p.Append("<details><summary>").Append(a.Sources.Count).Append(a.Sources.Count == 1 ? " source" : " sources").Append("</summary><ul>");
                foreach (string s in a.Sources) p.Append("<li class='mono'>").Append(E(s)).Append("</li>");
                p.Append("</ul></details>");
            }
            p.Append("</div></div>");
        }

        static void TraceSection(StringBuilder p, ScanResult r, string title, string[] kinds, string emptyNote)
        {
            p.Append("<div class='sec'>").Append(E(title)).Append("</div>");
            List<TraceHit> hits = r.Traces.Where(t => Array.IndexOf(kinds, t.Kind) >= 0).OrderByDescending(t => t.Level).ToList();
            if (hits.Count == 0) { p.Append("<div class='empty'>").Append(E(emptyNote)).Append("</div>"); return; }
            foreach (TraceHit t in hits)
            {
                string cls = t.Level >= 2 ? " strong" : (t.Level == 1 ? " hint" : "");
                p.Append("<div class='row").Append(cls).Append("' data-q='").Append(E((t.Title + " " + t.Detail).ToLowerInvariant())).Append("'><div class='main'>");
                p.Append("<div class='name'>").Append(E(t.Title));
                if (t.Level >= 2) p.Append(" <span class='badge b-hit'>strong signal</span>");
                else if (t.Level == 1) p.Append(" <span class='badge b-warn'>hint</span>");
                p.Append("</div>");
                if (!string.IsNullOrEmpty(t.Detail)) p.Append("<div class='meta mono'>").Append(E(t.Detail)).Append("</div>");
                p.Append("</div></div>");
            }
        }

        // ---------- styl i skrypt ----------

        const string Css = @"
:root{--bg:#060708;--panel:#16181A;--line:rgba(255,255,255,.07);--line2:rgba(255,255,255,.12);--text:#F2F3F4;--dim:#9EA1A6;--faint:#62666B;--green:#6EE7B7;--amber:#E2C98A;--coral:#F0959A}
*{box-sizing:border-box}
html{background:var(--bg);-webkit-text-size-adjust:100%}
body{margin:0;color:var(--text);font:14px/1.55 'Montserrat','Segoe UI',system-ui,-apple-system,sans-serif;min-height:100vh}
.bgglow{position:fixed;inset:0 0 auto 0;height:520px;pointer-events:none;background:radial-gradient(760px 340px at 62% -6%,var(--glow),transparent 70%),radial-gradient(520px 300px at 0% 0%,rgba(201,205,214,.14),transparent 70%)}
.wrap{position:relative;max-width:980px;margin:0 auto;padding:44px 24px 70px}
.top{display:flex;align-items:center;gap:18px;margin-bottom:26px}
.brand{width:56px;height:56px;border-radius:19px;background:rgba(255,255,255,.07);border:1px solid var(--line2);display:grid;place-items:center;flex:none}
.title{flex:1;min-width:0}
h1{margin:0;font-size:28px;line-height:1.15;font-weight:700;letter-spacing:-.01em}
.title p{margin:4px 0 0;color:var(--dim);font-size:13px}
.btn{font:inherit;font-weight:700;font-size:12.5px;color:var(--text);background:rgba(255,255,255,.08);border:0;border-radius:14px;padding:11px 18px;cursor:pointer;transition:background .15s}
.btn:hover{background:rgba(255,255,255,.14)}
.verdict{display:flex;gap:16px;align-items:center;padding:18px 22px;border-radius:22px;border:1px solid var(--line2);margin-bottom:14px}
.verdict b{display:block;font-size:16px}
.verdict span:not(.dot){display:block;color:var(--dim);font-size:13px;margin-top:2px}
.verdict .dot{width:12px;height:12px;border-radius:50%;flex:none;box-shadow:0 0 0 6px rgba(255,255,255,.05)}
.v-ok{background:rgba(110,231,183,.07);border-color:rgba(110,231,183,.22)}.v-ok .dot{background:var(--green)}
.v-warn{background:rgba(226,201,138,.07);border-color:rgba(226,201,138,.24)}.v-warn .dot{background:var(--amber)}
.v-alert{background:rgba(240,149,154,.09);border-color:rgba(240,149,154,.3)}.v-alert .dot{background:var(--coral)}
.stats{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:12px;margin-bottom:26px}
.stat{padding:18px 20px;border-radius:20px;border:1px solid var(--line);background:linear-gradient(180deg,rgba(255,255,255,.08),rgba(255,255,255,.03))}
.stat b{display:block;font-size:32px;line-height:1.1;font-weight:700}
.stat span{display:block;margin-top:5px;color:var(--dim);font-size:12px}
.stat.hit b{color:var(--coral)}.stat.warn b{color:var(--amber)}
.bar{display:flex;gap:14px;align-items:center;justify-content:space-between;flex-wrap:wrap;margin-bottom:14px}
.tabs{display:flex;gap:8px;flex-wrap:wrap}
.tab{font:inherit;font-weight:700;font-size:13px;color:var(--dim);background:rgba(255,255,255,.06);border:0;border-radius:14px;padding:10px 16px;cursor:pointer;transition:background .15s,color .15s}
.tab:hover{background:rgba(255,255,255,.11);color:var(--text)}
.tab.on{background:var(--accent);color:#0A0B0C}
.tab i{font-style:normal;font-weight:700;font-size:11px;margin-left:9px;padding:2px 8px;border-radius:999px;background:rgba(255,255,255,.1)}
.tab.on i{background:rgba(0,0,0,.14)}
#q{font:inherit;font-size:13px;color:var(--text);background:rgba(255,255,255,.05);border:1px solid var(--line);border-radius:14px;padding:10px 16px;width:230px;outline:none}
#q:focus{border-color:var(--accent)}
#q::placeholder{color:var(--faint)}
.panel{display:none}.panel.on{display:block}
.box{border-radius:24px;border:1px solid var(--line);background:linear-gradient(180deg,rgba(255,255,255,.06),rgba(255,255,255,.02));padding:8px}
.sec{margin:18px 14px 6px;font-size:11px;font-weight:700;letter-spacing:.12em;text-transform:uppercase;color:var(--faint)}
.sec:first-child{margin-top:12px}
.row{display:flex;gap:14px;align-items:flex-start;padding:14px 14px;border-radius:16px;transition:background .12s}
.row+.row{border-top:1px solid var(--line);border-top-left-radius:0;border-top-right-radius:0}
.row:hover{background:rgba(255,255,255,.04)}
.row.hit{background:rgba(240,149,154,.07)}
.row.strong{background:rgba(240,149,154,.07)}
.av{width:42px;height:42px;border-radius:14px;background:rgba(255,255,255,.08);border:1px solid var(--line);display:grid;place-items:center;font-weight:700;font-size:16px;flex:none}
.row.hit .av{background:rgba(240,149,154,.16);border-color:rgba(240,149,154,.3);color:var(--coral)}
.main{min-width:0;flex:1}
.name{font-weight:700;font-size:14.5px;word-break:break-word}
.meta{color:var(--dim);font-size:12.5px;margin-top:2px;word-break:break-word}
.mono{font-family:'Cascadia Mono',Consolas,'SFMono-Regular',monospace;font-size:12px;color:var(--dim);word-break:break-all}
.copy{display:inline-block;margin-top:7px;padding:4px 10px;border-radius:9px;background:rgba(255,255,255,.06);cursor:pointer;transition:background .12s,color .12s}
.copy:hover{background:rgba(255,255,255,.12);color:var(--text)}
.badge{display:inline-block;vertical-align:middle;margin-left:4px;padding:2px 9px;border-radius:999px;font-size:10.5px;font-weight:700;letter-spacing:.02em}
.b-ok{background:rgba(110,231,183,.14);color:var(--green)}
.b-warn{background:rgba(226,201,138,.14);color:var(--amber)}
.b-hit{background:rgba(240,149,154,.16);color:var(--coral)}
.b-dim{background:rgba(255,255,255,.08);color:var(--dim)}
details{margin-top:8px;font-size:12.5px;color:var(--dim)}
summary{cursor:pointer;list-style:none;display:inline-block;padding:3px 10px;border-radius:9px;background:rgba(255,255,255,.05);font-weight:700;font-size:11.5px}
summary::-webkit-details-marker{display:none}
summary:hover{background:rgba(255,255,255,.1)}
details ul{margin:8px 0 0;padding:0 0 0 4px;list-style:none}
details li{padding:3px 0;word-break:break-all}
details li em{font-style:normal;color:var(--faint);margin-left:8px}
.empty{padding:22px 16px;color:var(--faint);text-align:center;font-size:13px}
.note{margin:6px 8px;padding:12px 16px;border-radius:14px;background:rgba(255,255,255,.04);color:var(--dim);font-size:12.5px}
.note.warn{background:rgba(226,201,138,.08);color:var(--amber)}
footer{margin-top:30px;text-align:center;color:var(--faint);font-size:12px}
footer p{margin:4px 0}
@media (max-width:640px){.wrap{padding:28px 16px 50px}h1{font-size:23px}.top{flex-wrap:wrap}#q{width:100%}}
@media print{
:root{--bg:#fff;--panel:#fff;--line:#e3e4e6;--line2:#d4d6d9;--text:#14161a;--dim:#4d5258;--faint:#80858c;--green:#0b7a55;--amber:#8a6a12;--coral:#b3333a}
html,body{background:#fff}.bgglow,.btn,.bar{display:none}
.panel{display:block !important;margin-bottom:16px;page-break-inside:auto}
.box,.stat,.verdict{background:#fff !important;border:1px solid #d4d6d9 !important}
.row{page-break-inside:avoid}.av,.copy,.note,summary{background:#f1f2f3 !important}
.badge{border:1px solid currentColor;background:#fff !important}
details[open] ul,details ul{display:block}
}
";

        const string Js = @"
(function(){
var tabs=document.querySelectorAll('.tab'),panels=document.querySelectorAll('.panel'),q=document.getElementById('q');
function filter(){
  var v=(q.value||'').toLowerCase().replace(/^\s+|\s+$/g,'');
  var rows=document.querySelectorAll('.panel.on .row[data-q]');
  for(var i=0;i<rows.length;i++){
    rows[i].style.display=(!v||rows[i].getAttribute('data-q').indexOf(v)>=0)?'':'none';
  }
}
function show(id){
  for(var i=0;i<tabs.length;i++) tabs[i].className='tab'+(tabs[i].getAttribute('data-t')===id?' on':'');
  for(var j=0;j<panels.length;j++) panels[j].className='panel'+(panels[j].id==='p-'+id?' on':'');
  filter();
}
for(var i=0;i<tabs.length;i++){ tabs[i].onclick=function(){ show(this.getAttribute('data-t')); }; }
q.oninput=filter;
function copyText(v){
  if(navigator.clipboard&&navigator.clipboard.writeText){ navigator.clipboard.writeText(v); return; }
  var t=document.createElement('textarea'); t.value=v; document.body.appendChild(t); t.select();
  try{ document.execCommand('copy'); }catch(e){}
  document.body.removeChild(t);
}
function flash(el){
  var o=el.getAttribute('data-orig')||el.textContent;
  el.setAttribute('data-orig',o);
  el.textContent='Copied';
  setTimeout(function(){ el.textContent=o; },900);
}
document.addEventListener('click',function(e){
  var t=e.target;
  while(t&&t!==document){
    if(t.getAttribute&&t.getAttribute('data-copy')){ copyText(t.getAttribute('data-copy')); flash(t); return; }
    t=t.parentNode;
  }
});
})();
";
    }
}
