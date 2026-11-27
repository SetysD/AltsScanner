using System.Collections.Generic;

namespace AltScan
{
    class ScanOptions
    {
        public List<string> Targets = new List<string>();
        public bool Minecraft = true, Mojang, Discord, History, Usn;
    }

    class Account
    {
        public string Nick;
        public List<string> Sources = new List<string>();
        public string Match;
        public double Score;                                  // 0..1, najlepsze dopasowanie do podanych nickow
        public string Uuid = "";                              // UUID, jesli launcher go zapisal
        public string Kind = "";                              // "premium" / "offline" (bez licencji) / ""
        public List<string> Aliases = new List<string>();     // wczesniejsze nicki tego samego konta
        public List<string[]> NameHistory = new List<string[]>(); // {nick, data zmiany} - pelna historia nickow konta premium
        public List<string> MergedNicks = new List<string>();     // stare nicki, ktore mialy wlasny wiersz i zostaly zlaczone z tym kontem
        public List<string> Targets = new List<string>();
    }

    class UnresolvedUuid
    {
        public string Uuid;
        public List<string> Sources = new List<string>();
    }

    class PastEntry
    {
        public string Kind, Value, First, Last;
    }

    class ScanResult
    {
        public List<Account> Accounts = new List<Account>();
        public List<Account> Seen = new List<Account>(); // gracze widziani na serwerach (usercache)
        public List<string[]> Discord = new List<string[]>(); // {wariant, id}
        public List<UnresolvedUuid> Unresolved = new List<UnresolvedUuid>();
        public string MojangNote = "";
        public List<string> OldNicksHidden = new List<string>(); // "stary -> aktualny": konta ukryte, bo to tylko stary nick konta premium
        public string DiscordNote = "";
        public bool HistoryEnabled;
        public string HistoryPath = "";
        public string HistoryWarning;
        public List<string> HistoryPresent = new List<string>();
        public List<PastEntry> HistoryPast = new List<PastEntry>();
        public bool UsnEnabled;
        public string UsnError;
        public List<string[]> UsnHits = new List<string[]>(); // {czas, plik, powód}
        public List<TraceHit> Traces = new List<TraceHit>();  // bypassy, sesje, Prefetch, menedzery altow...
    }

    class LauncherHit
    {
        public string Launcher, Path;
        public bool IsCache;
        public HashSet<string> Names = new HashSet<string>();
        public HashSet<string> Uuids = new HashSet<string>();
        public List<string[]> Pairs = new List<string[]>(); // {nick, uuid} z tego samego wpisu
    }
}
