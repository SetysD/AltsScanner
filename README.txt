AltScan
Styl (v27): wzorowany na odtwarzaczu Cadence - czern z szara poswiata na dole, krój Montserrat, polprzezroczyste karty, wygaszane krawedzie listy.

SKANY (strona "Wybor skanu"):
  Generic scan   - wszystko: Minecraft, Discord, historia, slady, USN
  Historia nickow (v26): konta premium maja pelna historie nickow (prawy przycisk na koncie); wiersze bedace tylko starym nickiem konta premium sa ukrywane (nota pod lista).
  Minecraft scan - launchery, logi, foldery cheatow, Mojang, historia, USN
  Discord scan   - tylko ID kont Discorda
Wyniki pokazuja tylko zakladki pasujace do wybranego skanu.

CO WYKRYWA SKAN MINECRAFT (v17)
  Konta
    - pliki launcherow: oficjalny, Lunar, Prism/PolyMC/MultiMC, Feather, ATLauncher, SKLauncher, TLauncher, Badlion, Technic, usernamecache
    - pary nick+UUID z jednego wpisu: gdy Mojang zwroci inny nick dla tego UUID, stary nick jest pokazany jako "previously" (zmiana nicku, nie alt)
    - rodzaj konta: UUID zgodny z MD5("OfflinePlayer:"+nick) = konto bez licencji (offline); UUID potwierdzony przez Mojang = premium
    - logi: latest.log, logi Lunara/Feathera/Badliona, instancje launcherow, crash-reporty, folder --gameDir uruchomionej gry
      wzorce: "Setting user:", "--username", "[LC Accounts] Loaded content for", "Adding session:", "mcUsername", LocalPlayer['nick']
    - uruchomiona gra: --username / --uuid / --gameDir z linii polecen javaw (tokeny --accessToken nie sa czytane)
    - pamiec procesow javaw i launcherow (Feather, Lunar, Badlion): te same slady co w mc_alts_detection, ale dla wszystkich procesow,
      ASCII i UTF-16, w kawalkach z nakladka, z limitem czasu (40 s)
    - menedzery altow i listy: Meteor (accounts.nbt), Wurst, LiquidBounce, Essential, pliki alts/accounts*.json|txt|nbt w .minecraft
      (dla list "nick:haslo" czytany jest tylko nick)
    - dopasowanie do podanych nickow: wielkosc liter, "_", cyfry zamiast liter, cyfry na koncu, zawieranie, dystans edycyjny, wspolny poczatek
  Slady (zakladka Traces)
    - msadres.dll (bypass Bruzen), wolumeny zamontowane w folderze (utrudnianie USN) - z mc_alts_detection
    - wyczyszczone dzienniki zdarzen (Security 1102, System 104), wylaczony lub pusty Prefetch,
      dziennik USN utworzony dlugo po instalacji Windows lub obejmujacy tylko ostatnie minuty
    - Prefetch: kiedy ostatnio uruchamiano javaw i launchery (takze juz odinstalowane)
    - znane foldery cheatow w .minecraft
    - USN Journal: skasowane/zmienione pliki list kont, logow, launcherow i Prefetch (niezalezne od jezyka Windows)
  Discord (v19): dodatkowo skan pamieci dzialajacych klientow Discorda i przegladarek (obiekt uzytkownika id+username+avatar), pliki cache i Sentry,
    wykrywanie wyczyszczonego folderu Local Storage
  Discord (v18): wlasciwy parser LevelDB z dekompresja Snappy (pliki .ldb) - lista kont z przelacznika (MultiAccountStore) i user_id_cache,
    automatyczne wykrywanie klientow (kazdy folder z "cord" w nazwie), komunikat diagnostyczny gdy nic nie znaleziono lub pliki sa zablokowane
  Discord: data utworzenia konta wyliczana z ID, wiecej klientow i przegladarek (Session Storage)
Wszystko to wskazowki dla moderatora, nie dowody. Zrodla: Walk po JSON-ach pomija klucze z tokenami, haslami i mailami.

Lokalny skaner sladow kont Minecraft i Discord, do uzycia podczas screenshare - tylko za zgoda gracza.
Skan tylko czyta pliki. Nic nie usuwa, nie zmienia i nie wysyla (poza UUID, o ktore pytamy Mojanga oraz crafty.gg / laby.net po historie nickow).
Tokeny, hasla i maile nie sa czytane.

BUDOWANIE
  1. Zainstaluj .NET SDK 8 lub nowszy (dotnet.microsoft.com/download).
  2. Uruchom build.bat (dotnet build -c Release). Pierwszy raz potrzebny jest internet (pakiet NuGet z referencjami .NET Framework).
  3. Wynik: bin\Release\net48\AltScan.exe

Program wymaga uprawnien administratora (USN Journal). Zmiana: app.manifest -> requestedExecutionLevel level="asInvoker".

RAPORT I OKNA (v38)
  Przycisk raportu otwiera wlasne okno zapisu (SaveDialog): wybor folderu, formatu i nazwy.
    Report (.html) - ladny, samodzielny raport (werdykt, liczby, zakladki, wyszukiwarka, kopiowanie ID, druk do PDF)
    Data (.json)   - surowe dane jak wczesniej
  ReportBuilder.cs buduje raport HTML, ReportFonts.cs to osadzony Montserrat (WOFF, base64).
  DialogWindow (Scan rules, Delete history) - nowy wyglad: karty, poswiata w kolorze trybu, animacja; Delete history ma koralowy akcent i pokazuje rozmiar pliku.

PLIKI
  AltScan.csproj      projekt (net48, WPF)
  app.manifest        uprawnienia administratora
  app.ico             ikona (logo S, białe na czarnym)
  Palette.cs          akcent zmieniany w czasie dzialania (strona glowna: bialy, skany: pomaranczowy/zielony/niebieski)
  Theme.xaml          kolory, czcionki, rozmiary, logo S jako geometria LogoS (tu zmieniasz wyglad)
  Icons.xaml          ikony liniowe (styl Lucide) jako geometrie IcHome, IcHelp...
  SvgIcon.cs          kontrolka rysujaca te ikony (kolor z Foreground)
  App.xaml            style kart, przyciskow, menu bocznego, przelacznikow
  MainWindow.xaml     uklad okna: sidebar + strony (Wybor skanu na caly ekran, Skanowanie z orbem, Wyniki)
  ScanRingControl.cs  czysty pierscien postepu z procentami (strona skanowania)
  BackdropControl.cs zywe tlo w stylu Ocean (zorza, orbity, drobinki)
  MainWindow.xaml.cs  obsluga okna
  RowVm.cs            wiersze list wynikow
  Scanner.cs          caly skan (launchery, logi, Discord, Mojang, USN, historia)
  Detect.cs           pamiec procesow, sesje gry, menedzery altow, bypassy, Prefetch, dzienniki zdarzen
  Models.cs           typy wynikow
  Native.cs           ciemny pasek tytulu
  Fonts\              Inter (licencja SIL OFL 1.1)

HISTORIA
  %APPDATA%\AltScan\history.json - lokalna, nigdzie nie wysylana. Gracz moze ja usunac (przycisk "Usun historie").
