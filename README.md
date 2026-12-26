# Gameview

[English](README.en.md)

Macht aus einem PC eine Konsole: Vollbild-Oberfläche für alle installierten Spiele, komplett mit dem Controller bedienbar. Eine einzelne native Programmdatei für Windows, Linux und macOS (C#/.NET, Avalonia), ohne Browser und ohne Installation.

![Startseite im Gameview-Skin](docs/gameview.jpg)

Der eigene Skin: Jedes Spiel ist ein schmaler Spalt. Was du auswählst, geht auf, und die Schrift wird mit ihm breit. Farbe hat nur, was gerade offen ist.

![Bibliothek, Spielseite, Trophäen, Ausschalten-Menü und Jahresrückblick im Gameview-Skin](docs/gameview-menus.jpg)

| Xbox-Stil | PS5-Stil | PS4-Stil | Switch-Stil |
|---|---|---|---|
| ![Xbox-Stil](docs/xbox.jpg) | ![PS5-Stil](docs/ps5.jpg) | ![PS4-Stil](docs/ps4.jpg) | ![Switch-Stil](docs/switch.jpg) |

Die Spiele auf den Bildern sind erfunden (Startoption `--demo`), die Motive gemeinfreie Gemälde und Fotos.

## Der erste Start

![Einführung: Funke erwacht, macht das Licht an und zeigt dir die Skins](docs/intro.jpg)

Kein Einrichtungsassistent, sondern ein Urknall: Du hältst eine Taste, bis ein Funke explodiert. Heraus kommt Funke, der dich von da an begleitet. Räumliche Welten, bis zu 15.000 Lichtpunkte und die Musik werden in Echtzeit berechnet. Zum Schluss fliegt Funke durch die dunkle Oberfläche und macht das Licht an. Noch einmal ansehen: Einstellungen › „Einführung ansehen“.

![Controller-Demo: Galaxien, Kaleidoskop, Bogen, Dauerfeuer, Lichtrennen und Flug](docs/demo.jpg)

- **Controller-Demo:** Acht Stationen und sieben Sterne zum Sammeln.
  1. Dein Controller aus Licht: kippen und Tasten drücken
  2. Mit den Sticks zwei Galaxien drehen, bis sie verschmelzen. Dabei siehst du Reichweite und Drift
  3. Lichter fangen durch Neigen und Drehen (DualSense, DualShock 4, Switch)
  4. Mit dem Finger ein Kaleidoskop malen (DualSense, DualShock 4)
  5. Den Bogen spannen, Funke ist der Pfeil
  6. Dauerfeuer im Tunnel
  7. Lichtrennen: Startampel, Turboringe, mit 300 durch die Lichtmauer und dann voll bremsen. Die beste Zeit zählt
  8. Über den Wolken durch zwölf Ringe fliegen

  Die adaptiven Trigger der DualSense machen mit, andere Controller vibrieren.
- **Skins zum Anfassen:** Jede Welt reagiert auf Stick, Bewegung und Trigger. „Hineinsehen“ öffnet ein Fenster zur echten Oberfläche in diesem Skin.
- **Alles im Skin:** Startseite, Trophäen, Freunde, Galerie, Einstellungen, Tastatur, Dialoge, Spielstart, Jahresrückblick und Ruhemodus sind in jedem Skin anders gebaut, auch Übergänge und Töne. Die Töne berechnet Gameview selbst, in Stereo mit Raumklang.
- **Jederzeit zurück:** Menü-Taste › „Skin wechseln“ führt von jeder Seite in die Skin-Auswahl. Mit Menü-Taste › „Einführung und Controller-Test“ siehst du die ganze Einführung oder nur die Demo noch einmal, etwa mit einem neuen Controller.

![Trophäen in den anderen vier Skins](docs/menus.jpg)

## Was es kann

- **Findet Spiele** aus Steam, Epic Games, Xbox/Game Pass, GOG, Ubisoft Connect, EA App und Battle.net. Andere fügst du als `.exe` hinzu.
- **Fünf Skins**: Xbox-, PS5-, PS4-, Switch-Stil und ein eigener. Jeder mit eigenem Aufbau, eigenen Menüs, eigenen Tönen und eigener Startanimation. Umschalten unter Einstellungen.
- **Spielseite, Ordner, eigene Bilder**: Cover und Hintergrund je Spiel austauschen, Spiele in Ordner sortieren, Profil mit Name und Bild.
- **Cover, Hintergründe und Beschreibungen** kommen automatisch aus dem Steam-Shop, auch für Spiele anderer Launcher.
- **Startet wie eine Konsole**: Gameview bleibt vorne, bis das Fenster des Spiels wirklich da ist, und liegt danach dahinter. Launcher und Desktop siehst du nicht. Möchte der Launcher etwas wissen, holt ihn ein Knopf hervor (Windows).
- **Titelmusik** wie auf der PS5: aus dem Spielordner, als Hörprobe von iTunes oder deine eigene Datei.
- **Steam-Freunde**: sehen, wer online ist und was gespielt wird, Nachricht schreiben, dasselbe Spiel starten.
- **Schnellmenü im Spiel**: Home-Taste oder Strg+Alt+G öffnet Lautstärke, Spielzeit und „Spiel beenden“, dazu Tonausgabe wechseln, Akkustand, FPS, Temperatur der Grafikkarte und Auslastung.
- **Trophäen** auf der Spielseite, mit Fortschritt und Seltenheit. Steam und GOG gehen von selbst, aus den Dateien der Launcher. Epic braucht eine Anmeldung in den Einstellungen. Für Xbox und Game Pass ist alles gebaut, es fehlt noch eine Anwendungs-ID von Microsoft.
- **Controller als Maus** (Windows): Will ein Launcher eine Anmeldung, bewegst du den Zeiger mit dem Stick und tippst auf einer Bildschirmtastatur.
- **Bluetooth und WLAN** direkt in Gameview: Controller koppeln, Netz auswählen, Passwort mit dem Controller eintippen. Auf dem Mac öffnen sich dafür die Systemeinstellungen.
- **Speicherplatz**: zeigt, wie viel jedes Spiel belegt, und löscht Spiele über ihren Launcher.
- **Deutsch und Englisch**: richtet sich nach dem System, umstellbar unter Einstellungen › Aussehen.
- **Bildschirm wählen**, wenn mehrere Monitore oder ein Fernseher angeschlossen sind.
- **Größere Schrift** und **weniger Bewegung** für bessere Lesbarkeit vom Sofa.
- **Spielstatus in Discord**, wenn du ihn einschaltest. Dafür trägst du einmal eine kostenlose Anwendungs-ID von Discord ein.
- **Screenshots und Clips** per Share-Taste, Tastatur oder Schnellmenü, mit Galerie und eingebautem Player.
- **Dein Jahr**: animierter Rückblick mit Spielzeit, Rangliste und Trophäen, in jedem Skin eine eigene Schau, auf Wunsch als Bild zum Teilen.
- **Ruhemodus**: Nach ein paar Minuten ohne Eingabe schweben deine Spiele durch die Welt des Skins, mit passender Uhr.
- **Retro-Spiele**: findet installierte Emulatoren und deine Spieldateien dazu. Emulatoren und Spiele bringt Gameview nicht mit.
- **Bis zu sechs Profile**, jedes mit eigenem Skin, eigenen Favoriten, Ordnern und eigener Spielzeit.
- **Nutzt die starke Grafikkarte**, auch in Notebooks mit zwei. Umstellen unter Einstellungen › System (Windows).
- **Controller**: Xbox, DualShock 4, DualSense, Switch Pro. Mit Vibration, die Tastensymbole passen sich an.
- **DualSense**: adaptive Trigger in den Menüs und auf Wunsch je Spiel (Pedale, Abzug, Dauerfeuer, Bogen), Lichtleiste in der Farbe des Skins. Am besten per USB.
- **Nicht installierte Steam-Spiele** stehen in der Bibliothek unter „Nicht installiert“ und lassen sich von dort installieren.
- **Erkennt Spiele, die du woanders startest**, etwa direkt in Steam, solange Gameview läuft: mit Optimierung, Spielzeit und Schnellmenü.
- **Updates** über GitHub-Releases, geprüft per SHA-256 und nur nach Rückfrage. Dafür muss das Repository öffentlich sein.
- **Optimiert beim Spielen** und stellt danach alles zurück, auch nach einem Absturz.

## Linux und macOS

| | Linux | macOS |
|---|---|---|
| Bibliothek | Steam, Epic, eigene Spiele | Steam, Epic, Windows-Steam in Wine, eigene Spiele |
| Steam-Spiele installieren | über Steam, das selbst das passende Proton nimmt | Mac-Version über Mac-Steam, Windows-Version über Windows-Steam in Wine |
| Epic-Spiele installieren | direkt in Gameview | direkt in Gameview |
| Windows-Spiele starten | GE-Proton über [umu-launcher](https://github.com/Open-Wine-Components/umu-launcher) | Apple-Chip: [Game Porting Toolkit](https://github.com/Gcenx/game-porting-toolkit), Intel: [Wine](https://github.com/Gcenx/macOS_Wine_builds) |
| Setup-Dateien (GOG, Battle.net und andere) | Menü › Spiele installieren | Menü › Spiele installieren |
| Optimierung | Energieprofil „performance“, GameMode falls installiert | Ruhezustand aufschieben |

- **Steam-Windows-Spiele auf dem Mac:** Menü › Spiele installieren › „Steam für Windows einrichten“. Gameview lädt [Wine](https://github.com/Gcenx/macOS_Wine_builds) 11.23 und [DXMT](https://github.com/3Shain/dxmt) (DirectX 10 und 11 auf Metal), installiert Steam von Valve und zeigt die Spiele daraus in der Bibliothek. DirectX-12-Spiele laufen damit nicht. Ohne eine kleine Änderung an Wine bliebe Steams Fenster schwarz; sie steht in [steam-browser.patch](packaging/wine/steam-browser.patch) und wird beim Bauen aus dem Wine-Quelltext übersetzt. Steams Browser läuft dadurch ohne seine Sandbox. Steams eigene Dateien bleiben unverändert.
- Die Werkzeuge lädt Gameview erst, wenn du sie brauchst, in fester Version und geprüft per SHA-256. Epic läuft über [legendary](https://github.com/legendary-gl/legendary).
- Jedes Windows-Programm bekommt eine eigene Umgebung.
- **Linux** braucht Python 3 für Proton und für Titelmusik `ffplay` oder `mpv`. Start: `tar -xzf Gameview-linux-x64.tar.gz && ./Gameview`.
- **Mac mit Apple-Chip** braucht Rosetta (`softwareupdate --install-rosetta`). Die App ist nicht beglaubigt: beim ersten Mal unter Systemeinstellungen › Datenschutz & Sicherheit „Dennoch öffnen“ wählen.
- **Was dort fehlt:** Screenshots und Clips, Anzeige im Spiel, Wechsel der Tonausgabe, Tastenkürzel, Retro-Spiele, Musik in der Einführung und automatische Updates. Hintergrundprogramme werden nicht gedrosselt, weil man das ohne Administratorrechte nicht zurücknehmen kann.
- **Nicht alles läuft.** Spiele mit Anti-Cheat verweigern oft den Start, und auf dem Mac ist die Auswahl deutlich kleiner als unter Linux. Ob ein Spiel läuft, steht bei [ProtonDB](https://www.protondb.com) (Linux).
- **Leistung** (Spielseite, Linux und Mac): Unter Linux Bildraten-Limit, FSR-Hochskalieren und Leistungsanzeige. Mit dem Paket `mangohud` misst Gameview beim Spielen mit und vergleicht die Einstellungen. Bei Steam-Spielen kopiert Gameview dafür die Startoptionen, die du in Steam einfügst.
- **Start-Doktor:** War ein Windows-Spiel, das Gameview selbst startet, gleich wieder zu, bietet Gameview für den nächsten Start eine andere Einstellung an.
- **DirectX 12 auf dem Mac (Beta, noch auf keinem Mac erprobt):** Menü › Spiele installieren › Steam für Windows › „Mit DirectX 12 einrichten“. Gameview lädt dafür die Hülle und das Wine des Projekts [Sikarugir](https://github.com/Sikarugir-App) mit Apples D3DMetal, nach dem Rezept von [Vapor](https://github.com/rhas1/Vapor), mit festen Prüfsummen. Braucht einen Apple-Chip, Rosetta und macOS 14.6. Das Startprogramm von Sikarugir ist nicht quelloffen, für D3DMetal gilt Apples Lizenz (nur privat). Spiele mit Anti-Cheat laufen meist trotzdem nicht.
- **Windows-Steam auf dem Mac** ist auf einem Test-Mac bei GitHub bis zum Anmeldefenster geprüft. Anmeldung, Herunterladen und Spielen noch nicht. Beim ersten Start aktualisiert sich Steam selbst; bleibt das hängen, Steam schließen und über Menü › Spiele installieren neu öffnen.
- **Noch nicht erprobt** mit echten Spielen, einem echten Epic-Konto, Proton selbst und dem Game Porting Toolkit.

## Was die Optimierung macht

| Eingriff | Standard |
|---|---|
| Energieplan auf Höchstleistung, ersatzweise Energiemodus „Beste Leistung“ | an |
| Browser, Cloud-Speicher, Messenger und andere Launcher auf niedrigste Priorität und in den Effizienzmodus, auch wenn sie erst während des Spiels starten | an |
| Spielprozess auf höhere Priorität | an |
| Bildschirmschoner und Standby aufschieben, solange ein Spiel läuft | immer |
| Ausgewählte Programme beim Spielstart schließen | keine ausgewählt |
| Temporäre Dateien löschen, die älter als 7 Tage sind | nur auf Knopfdruck |

„RAM-Booster“ und Registry-Tricks sind absichtlich nicht dabei, sie bringen nichts oder schaden.

## Was ins Internet geht

Kein Gameview-Konto, keine eigenen Server. Gameview fragt den Steam-Shop und iTunes nach den Namen und Nummern deiner Spiele und die Steam-Community nach den öffentlichen Profilen deiner Freunde. Für Trophäen fragt es dort die Seltenheit ab. Meldest du dich für Trophäen bei Epic oder Microsoft an, gehen diese Abfragen direkt dorthin, und die Anmeldung bleibt auf deinem PC. Der Spielstatus geht nur an das Discord auf deinem PC. Cover alter Konsolenspiele kommen aus der libretro-Sammlung auf GitHub. Dazu kommt die Suche nach Updates bei GitHub. Alles lässt sich in den Einstellungen abschalten. Freunde mit privatem Profil erscheinen als „Status verborgen“.

## Bedienung

| | Xbox | PlayStation | Tastatur |
|---|---|---|---|
| Starten / Auswählen | A | ✕ | Enter |
| Zurück | B | ○ | Esc |
| Favorit | X | □ | F |
| Mehr | Y | △ | M |
| Bereich wechseln | LB / RB | L1 / R1 | Q / E |
| Filter in der Bibliothek | LT / RT | L2 / R2 | 1 / 2 |
| Suche | Ansicht (360: Back) | Create (PS4: Share) | Strg+F |
| Ausschalten-Menü | Menü | Options | P |
| Gameview nach vorne holen | Home | PS | Strg+Alt+G |
| Screenshot | Share (Series X/S) | Stummtaste (DualSense) | Strg+Alt+S |
| Clip starten und beenden | Share lange | Stummtaste lange | Strg+Alt+R |

F11 schaltet das Vollbild um.

## Grenzen

- FPS werden am Bildschirm gemessen, höchstens also die Bildwiederholrate des Monitors. Dafür greift Gameview nicht ins Spiel ein.
- Die Anzeige im Spiel erscheint nicht über Spielen im exklusiven Vollbild. Randloses Fenster funktioniert.
- Die Temperatur der CPU fehlt, weil Windows sie nur mit einem Treiber mit Administratorrechten verrät.
- „Dein Jahr“ zählt pro Tag erst ab Version 0.5.0. Solange wenig gesammelt ist, zeigt es die gesamte Spielzeit und sagt das dazu.

## Bauen

Mit dem [.NET 10 SDK](https://dotnet.microsoft.com/download):

```
dotnet publish src/Gameview -c Release -r win-x64 -o publish
dotnet test
```

Für Linux `-r linux-x64`, für den Mac `-r osx-arm64` oder `-r osx-x64`. GitHub baut Windows und Linux bei jedem Push, den Mac beim Release, beim Start per Knopf oder mit `[mac]` in der Commit-Nachricht: Actions › Windows-Build › Artifacts.

Startoptionen: `--demo` (Beispielspiele, ändert nichts am PC), `--windowed`, `--background` (startet minimiert), `--intro` (Einführung zeigen), `--software` (bei Problemen mit dem Grafiktreiber), `--lang=en` oder `--lang=de` (Sprache).

Texte stehen im Code auf Deutsch in `T("…")`, die englischen dazu in [en.json](src/Gameview.Core/Lang/en.json). Ein Test meldet, wenn einer fehlt.

Gameview ist nicht mit Microsoft, Sony, Nintendo oder den Launcher-Anbietern verbunden.

## Release veröffentlichen

1. Version in `Directory.Build.props` erhöhen und den Text in `docs/release.md` anpassen.
2. Auf GitHub unter *Releases › Draft a new release* die passende Markierung anlegen, etwa `v0.5.0`, und veröffentlichen. Alternativ `git tag v0.5.0 && git push origin v0.5.0`.
3. GitHub baut und testet die App und hängt die Programme für Windows, Linux und Mac an. Das dauert etwa zehn Minuten. Passen Markierung und Version nicht zusammen oder schlägt ein Test fehl, wird nichts angehängt.

Liegt der Workflow auf `main`, geht es auch über *Actions › Windows-Build › Run workflow* mit dem Haken bei „Danach als Release veröffentlichen“.

## Lizenz

Gameview steht unter der [MIT-Lizenz](LICENSE): Du darfst den Code frei nutzen, ändern und weitergeben, solange der Lizenztext dabei bleibt.

- **Ausnahme Wine:** Die Änderung in [steam-browser.patch](packaging/wine/steam-browser.patch) und die daraus gebaute `kernelbase.dll` im Mac-Programm stehen wie Wine selbst unter der [LGPL 2.1](https://gitlab.winehq.org/wine/wine/-/blob/master/COPYING.LIB) oder neuer. Den Quelltext holt und übersetzt [build.sh](packaging/wine/build.sh).
- **Eingebaute Bausteine** behalten ihre eigenen Lizenzen: Avalonia, SkiaSharp, HarfBuzzSharp, NAudio, NVorbis, Vortice und SDL3-CS (MIT), SDL (zlib), ANGLE (BSD) und die Schriften Inter und [Archivo](src/Gameview/Assets/Schrift/OFL.txt) (OFL).
- **Bilder der Beispielspiele** sind gemeinfrei. Künstler und Quellen stehen in [QUELLEN.md](src/Gameview/Assets/Demo/QUELLEN.md).
- Programme, die Gameview bei Bedarf herunterlädt, bringen ihre eigenen Lizenzen mit.
