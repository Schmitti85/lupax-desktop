# Lupax Desktop

**Version 1.5.0**

Lupax Desktop ist eine kleine Stempeluhr für Lupax in der Windows-Taskleiste. Sie ist die Windows-Version des Lupax-Scriptile-Widgets vom iPhone und spricht dieselbe Lupax-Schnittstelle an wie das Widget.

## Changelog

Versionshinweise stehen in [`CHANGELOG.md`](CHANGELOG.md). Der Release-Workflow übernimmt den Abschnitt der getaggten Version als GitHub-Release-Text; „Nach Updates suchen“ zeigt diese Punkte im Popup.

## Was die App kann

- **Tray-Symbol neben der Uhr:**
  - **Grün:** eingestempelt.
  - **Orange:** Pause.
  - **Grau:** nicht eingestempelt.
  - **Grauer Ring:** Lupax nicht erreichbar oder nicht angemeldet.
  - Optionaler Fortschrittsring um das Symbol (Tages-Soll); wird höchstens einmal pro Minute neu gezeichnet.
  - Beim Darüberfahren zeigt der Tooltip den Stand, z. B. „Lupax · Eingestempelt seit 08:05 · 3:12 h · 3:12 h von 8:00 h“.
- **Linksklick** auf das Symbol öffnet oder schließt das Mini-Fenster.
- **Rechtsklick** öffnet das Menü:
  - Kommen/Gehen
  - Kommen mit Startzeit … (nur ausgestempelt)
  - Pause starten bzw. Pause beenden (nur eingestempelt)
  - Fenster anzeigen
  - Immer im Vordergrund
  - Kompaktmodus (an/aus)
  - Mit Windows starten
  - Darstellung (System, Hell, Dunkel)
  - Organisation wählen
  - Zugangsdaten ändern
  - Nach Updates suchen …
  - Automatisch nach Updates suchen (an/aus)
  - Soll-Arbeitszeit (6 / 7 / 7,5 / 8 / 8,5 / 9 h oder eigene; greift, wenn die API kein Tagesziel liefert)
  - Akzentfarbe (Presets, Windows-Akzent oder eigene Farbe; darunter auch Glas-Design)
  - Glas-Design … (Ein/Aus und Intensität 0–100 %, Acrylic-Blur)
  - Versionsanzeige, z. B. „Lupax Desktop v1.5.0“
  - Beenden
- **Mini-Fenster**, aufgebaut wie das große iOS-Widget:
  - „LUPAX“ oben links, daneben farbig der Stempelstatus (● Eingestempelt / Pause / Nicht eingestempelt / …); bei Platzmangel mit „…“ und Tooltip.
  - Große, sekündlich laufende Arbeitszeit (h:mm:ss, ohne Pausen). Während einer Pause bleibt sie stehen und wird gelb.
  - Schlanker Tagesfortschritt darunter (Soll aus API oder Einstellung); Tooltip „x:xx h von y:yy h“, ab 100 % Überstundenfarbe.
  - Großer Button **Kommen** (grün, volle Breite). Eingestempelt teilt sich die Zeile: **Gehen** (rot, 2/3) und **Pause** (1/3). Während einer Pause heißt der kleine Button **Weiter** (orange) und beendet die Pause. Ein Klick reicht. Während einer Anfrage sind beide Buttons gesperrt.
  - **Vergessen einzustempeln?** Ausgestempelt sitzt rechts neben „Kommen“ ein kleiner Uhr-Button. Gleiches gibt es im Rechtsklick-Menü als „Kommen mit Startzeit …“.
    - Beides öffnet den Dialog „Startzeit wählen“ mit Stunde und Minute. Vorgegeben ist die aktuelle Zeit, auf 5 Minuten abgerundet. Das Datum ist immer heute.
    - Die Startzeit darf nicht in der Zukunft liegen. Mit „Einstempeln“ wird ab dieser Uhrzeit eingestempelt.
    - Die App schickt dieselbe Anfrage wie die Lupax-Web-App im Dialog „Arbeit starten“ mit geänderter Uhrzeit: `date` = gewählte Startzeit, `date_ref` = jetzt.
    - Der normale „Kommen“-Klick stempelt weiterhin sofort mit der aktuellen Zeit.
  - **Hinweise und Fehler** (z. B. „Pause läuft erst seit weniger als einer Minute – bitte kurz warten“, „Bereits eingestempelt“, Verbindungsfehler) erscheinen als kleines Popup mit vollständigem Text und „OK“ (Enter/Esc schließen).
    - Das Popup liegt über dem Mini-Fenster, ist dieses ausgeblendet, unten rechts beim Tray. Das Mini-Fenster bleibt dabei offen.
    - Erfolgsmeldungen („Gekommen um …“, „Pause seit …“) kommen weiter als Tray-Sprechblase.
    - Ist eine Zeile im Fenster zu lang, wird sie mit „…“ gekürzt; der volle Text steht im Tooltip. Eine gekürzte Meldungszeile lässt sich anklicken und öffnet das Popup.
  - Nach dem Start bzw. Ende einer Pause erscheint eine Windows-Meldung, z. B. „Pause seit 12:00“ oder „Pause beendet – 0:30 h“.
  - **Gehen** während einer Pause beendet zuerst die Pause, wie im Widget.
  - Darunter (nur Vollansicht) der **Kontostand** groß und zentriert, z. B. „Konto +3:30 h“, und die Woche **Mo–So**, z. B. „KW 50 · 07.–13. Dez · 33:15 h“:
    - Rechts daneben stehen fest ◀ Heute ▶. Mit den Pfeilen blätterst du, „Heute“ springt zur aktuellen Woche zurück. In der aktuellen Woche ist „Heute“ blass.
    - Du kannst bis zu 52 Wochen zurück, aber nicht in die Zukunft.
    - Der heutige Tag ist hervorgehoben. Samstag und Sonntag erscheinen immer; leere Wochenend-Zeilen sind etwas blasser.
  - **Kompaktmodus:** blendet Kontostand und Wochenansicht aus und macht das Fenster niedriger (Kopf-Status, Zeit, Buttons und Meldung bleiben). Umschalten über den Pfeil oben rechts neben Darstellung oder über das Tray-Menü. Die Oberkante bleibt stehen; die Höhe animiert sanft (wenn Windows-Animationseffekte an sind).
  - Oben rechts: Fluent-Icons für Kompakt, Darstellung, Akzentfarbe, Glas-Design, Anheften und Schließen. Der Status neben „LUPAX“ wird bei Platzmangel mit „…“ gekürzt.
  - Unter Windows 11: abgerundete Ecken; Akzentfarbe (Windows oder selbst gewählt) für Primäraktionen, Fortschritt, heutige Zeile und Tray-Ring. Optional Glas-Design (Acrylic-Blur, Intensität in `settings.json` als `GlassIntensity`).
  - Tasten: ← → blättern, Pos1 = aktuelle Woche, F5 = aktualisieren, Esc = ausblenden.
- **Fensterverhalten:**
  - Ohne gespeicherte Position erscheint das Fenster unten rechts über der Taskleiste.
  - Du kannst es an einer freien Stelle verschieben; die Position wird gemerkt und gilt für Tray-Klick und Neustart – auch auf einem zweiten Monitor.
  - Ist der Monitor weg, öffnet es wieder unten rechts am Hauptbildschirm; sonst wird nur in den sichtbaren Bereich geklemmt.
  - **Immer im Vordergrund** (Anheften) hält das Fenster nur über anderen Fenstern (TopMost). Ohne Anheften bleibt es sichtbar und rutscht hinter andere Fenster, wenn du woanders hinklickst – es blendet sich nicht mehr von selbst aus.
  - **Tray-Linksklick:** Vordergrundfenster ausblenden; sonst anzeigen bzw. nach vorne holen. × und Esc blenden in die Taskleiste aus.
- **Aktualisierung der Daten:**
  - Der Status wird automatisch alle 60 Sekunden und beim Öffnen des Fensters neu geladen. Im Fenster lädt F5 sofort neu.
  - Wochen werden gespeichert, Blättern zeigt sie deshalb sofort an. Nachgeladen wird im Hintergrund.
- **Hell/Dunkel:**
  - Das Symbol oben rechts im Fenster wechselt bei jedem Klick: Hell (Sonne) → Dunkel (Mond) → System (Bildschirm). Beim Darüberfahren zeigt es den aktuellen Modus.
  - Dieselbe Auswahl gibt es im Rechtsklick-Menü unter **Darstellung**.
  - „System“ ist voreingestellt und folgt dem Windows-Modus (Einstellungen → Personalisierung → Farben), auch wenn du ihn im laufenden Betrieb änderst.
  - Die Darstellung gilt für das Fenster, den Anmelde- und den Organisationsdialog und das Rechtsklick-Menü. Sie wird in `settings.json` gespeichert.
- Nach dem Stempeln erscheint eine kurze Windows-Meldung, z. B. „Gekommen um 08:05“ oder „Gegangen um 16:30 – 8:00 h“.
- **Sicherheitsprüfungen wie im Widget:**
  - Eine Buchung, die älter als 20 Stunden ist, wird nicht automatisch beendet.
  - Bei mehreren offenen Projekt-Einträgen kommt der Hinweis „Bitte in Lupax prüfen“.
  - Laufende Pausen werden vor dem Gehen beendet, Pausenvorschläge von Lupax übernommen.
- **Pause wie in der Lupax-Web-App:** Die App schickt dieselben Anfragen wie die Dialoge „Pause starten“ und „Pause beenden“ der Web-App:
  - Start: `POST /v1/organizations/{org}/work-schedule-break` mit `{organization, ws, start}`.
  - Ende: `PATCH /v1/organizations/{org}/work-schedule-break/{id}` mit `{id, organization, ws, start, end}`.
  - Wie in der Web-App gelten volle Minuten. Eine Pause lässt sich deshalb frühestens in der nächsten Minute beenden.
- Die App läuft nur einmal. Ein zweiter Start holt das vorhandene Fenster nach vorne.

## Updates

- **Nach Updates suchen …** im Rechtsklick-Menü fragt bei GitHub nach der neuesten Version: `https://github.com/Schmitti85/lupax-desktop/releases`. Dazu braucht es kein Konto und keinen Token.
  - Gibt es eine neuere Version, erscheint „Version X verfügbar (du hast Y). Jetzt aktualisieren?“ und darunter die kurzen Punkte aus dem Release-Text (CHANGELOG). Ohne brauchbaren Text entfällt dieser Block – es gibt keinen Changelog-Link.
  - Bei „Jetzt aktualisieren“ lädt die App `LupaxDesktop.exe` aus dem Release in den Temp-Ordner. Sie prüft die Größe und, falls das Release eine `LupaxDesktop.exe.sha256` enthält, die Prüfsumme.
  - Danach benennt sie die laufende EXE in `LupaxDesktop.old.exe` um, legt die neue an ihre Stelle und startet sie neu. Die alte Datei wird beim nächsten Start gelöscht. Pfad, Autostart und Einstellungen bleiben gleich.
  - Ist alles aktuell, kommt „Du hast die neueste Version (Y).“ Ohne Internet oder solange noch kein Release veröffentlicht ist, erscheint ein entsprechender Hinweis.
- **Automatisch nach Updates suchen** (voreingestellt an): einmal am Tag kurz nach dem Start, still. Ein Popup erscheint nur, wenn es ein Update gibt.
- Die EXE muss in einem Ordner liegen, in den du schreiben darfst (z. B. Dokumente, nicht „Programme“).

### Neue Version veröffentlichen

Im Projekt liegt `.github/workflows/release.yml`. Sobald der Code im GitHub-Repo `Schmitti85/lupax-desktop` liegt, genügt ein Tag:

```
git tag v1.2.0
git push origin v1.2.0
```

GitHub Actions führt dann die Tests aus und baut die EXE. Anschließend erstellt es das Release mit `LupaxDesktop.exe`, `LupaxDesktop.exe.sha256` und dem passenden Abschnitt aus `CHANGELOG.md` (ohne `--generate-notes`). Fehlt `## X.Y.Z` in der Changelog-Datei, bricht der Build ab. Die Version im Tag muss `vX.Y.Z` sein und höher als die installierte.

**Quellcode privat, Releases öffentlich:** Ein privates Repo hat auch private Releases, und die App fragt ohne Zugangsschlüssel. Für diesen Fall gibt es zwei Schritte:
- Lege ein zweites, öffentliches Repo an, z. B. `Schmitti85/lupax-desktop-releases`. Setze im Code-Repo die Actions-Variable `RELEASES_REPO` und das Secret `RELEASES_TOKEN` (Fine-grained Token mit „Contents: Read and write“ nur für das Releases-Repo). Die Anleitung steht oben in `release.yml`.
- Ändere in `src/Lupax.Core/Updates.cs` die Konstante `ReleaseRepo` auf dasselbe Repo.

## Installation

1. Lege `LupaxDesktop.exe` in einen Ordner deiner Wahl, z. B. `C:\Users\<du>\Documents\Website Tools\Lupax Desktop`.
2. Starte die EXE per Doppelklick. Eine .NET-Installation ist nicht nötig, die EXE enthält alles.
3. Beim ersten Start fragt die App nach E-Mail und Passwort deines Lupax-Kontos. Sie prüft die Daten direkt bei Lupax.

**Windows-SmartScreen:** Die EXE ist nicht signiert. Beim ersten Start meldet Windows deshalb eventuell „Der Computer wurde durch Windows geschützt“. Klicke auf **Weitere Informationen → Trotzdem ausführen**.

**Autostart:** Rechtsklick auf das Tray-Symbol → **Mit Windows starten**. Dabei trägt die App sich unter
`HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` als „Lupax Desktop“ ein. Verschiebst du die EXE später, passt sie den Eintrag beim nächsten Start selbst an.

Tipp: Damit das Symbol immer sichtbar ist und nicht im Überlauf „^“ verschwindet, öffne Einstellungen → Personalisierung → Taskleiste → Andere Symbole der Taskleiste und schalte „LupaxDesktop“ ein.

## Wo die Daten liegen

Alles liegt im Ordner `%APPDATA%\Lupax Desktop\`, also `C:\Users\<du>\AppData\Roaming\Lupax Desktop\`:

| Datei | Inhalt |
|---|---|
| `settings.json` | Die E-Mail steht im Klartext. Passwort und Lupax-Token sind **verschlüsselt** (Windows-DPAPI, nur für dein Windows-Konto auf diesem PC lesbar). Außerdem gewählte Organisation, „Immer im Vordergrund“, Kompaktmodus (`CompactMode`), Darstellung (`ThemeMode`: system, light oder dark), Akzentfarbe (`AccentColor`: null = Windows, sonst `#RRGGBB`) und Fensterposition (`WindowLeft`/`WindowTop`/`WindowScreen`). |
| `cache.json` | Letzter Status, Kontostand und gespeicherte Wochen für die Offline-Anzeige und schnelles Blättern. Wochen, die älter als 400 Tage sind, werden gelöscht. |
| `fehler.log` | Nur technische Fehlermeldungen, ohne Zugangsdaten. |

Das Passwort steht nirgends im Klartext, weder in Dateien noch im Fehlerprotokoll. Im Quellcode stehen keine Zugangsdaten.

**Deinstallieren:** Schalte „Mit Windows starten“ aus, beende die App, lösche die EXE und den Ordner `%APPDATA%\Lupax Desktop`.

## Selbst bauen

Voraussetzung ist das .NET 8 SDK. Gebaut werden kann unter Windows oder Linux, unter Linux dank `EnableWindowsTargeting`.

```
dotnet test tests/Lupax.Core.Tests          # Tests (brauchen Node.js für den Lupax-Mock)
dotnet publish src/LupaxDesktop -c Release -r win-x64 --self-contained true   -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o release
```

Danach liegt die EXE in `release/LupaxDesktop.exe`.

### Projektaufbau

- `src/Lupax.Core` (net8.0, ohne Windows-Abhängigkeiten): Lupax-API, Status, Woche, Formate, Speicher. Die Logik ist 1:1 aus `Lupax-Widget-Scriptile.js` übernommen:
  - login, api, resolveOrg, overtimeText, normalizeCurrent
  - clockIn, clockOut, toggle
  - normalizeWeek, weekRows
- `src/LupaxDesktop` (net8.0-windows, WinForms): Tray-Symbol, Menü, Mini-Fenster, Anmelde- und Organisationsdialog, DPAPI, Autostart.
- `tests/Lupax.Core.Tests` (xUnit): Die Tests starten den Lupax-Mock (`reference/mock-lupax-server.mjs`) und führen zum Vergleich das **Original-Widget** unter Node aus (`reference/run-widget.mjs`). Geprüft wird, dass Anfragen, Request-Bodies (Kommen, Gehen, Pause, Pausenvorschlag), Meldungen und die Wochenauswertung identisch sind.

### Gegen eine Test-API laufen lassen

Die API-Adresse lässt sich für Tests ändern. Es gilt die erste der folgenden Angaben, die gesetzt ist:

1. Startparameter `--api=http://127.0.0.1:18791/api`
2. Umgebungsvariable `LUPAX_API_BASE`
3. `"ApiBase"` in `settings.json`

Ohne Angabe gilt `https://api.lupax.org/api`.
