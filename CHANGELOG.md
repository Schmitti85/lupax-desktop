# Changelog

Kurze Hinweise zu jeder Version. Der Release-Workflow übernimmt den Abschnitt `## X.Y.Z` als GitHub-Release-Text; die App zeigt ihn im Update-Popup.

## 1.7.0
- Tagesdetails per Klick auf einen Wochentag: Zeitstrahl mit Kommen, Pausen und Gehen, Projekt-Chip sowie Summen Zeit / Pause / Gesamt.
- Pausen im Zeitstrahl bearbeiten, hinzufügen und entfernen (mit Bestätigung); Ende und Kommentar speichern.
- Arbeitszeit nachtragen für vergangene Tage (Datum, Beginn/Ende, optional Pause, Projekt, Kommentar).
- Eintrag löschen mit Bestätigungsdialog.
- Aufpolierte Optik: Fluent-Dropdowns, abgerundete Datums- und Kommentarfelder, klarer Zeitstrahl, hell und dunkel.

## 1.6.4
- Akzentfarbe-Popup: Schließen-Symbol ✕ oben rechts; zusätzlich Esc, erneuter Klick auf das Farbsymbol und Klick ins Mini-Fenster.
- Farbpunkte glatt abgerundet (ohne eckige Fransen), Hover-/Auswahlring DPI-skaliert.
- Preview `--preview-accent` / `--screenshot` wartet, bis das Popup gezeichnet ist.

## 1.6.3
- Dialog „Arbeit starten“: korrekte Darstellung bei Windows-Skalierung 125/150 %, keine Rand-Artefakte mehr.
- Runde Markierung für Stunde/Minute und abgerundete Schnellknöpfe (Jetzt, −15/−30 min).
- Preview-Schalter `--preview-dialog` / `--screenshot` (nur Fake-Daten, ohne API und Einstellungen).

## 1.6.2
- Glas-Design entfernt (Acrylic, Einstellung, Akzentfarbe-Popup und Tray-Eintrag).
- Dialog „Arbeit starten“: Zeitfeld ohne eckige Rand-Artefakte, zentrierte Segment-Markierung, Chips auf einer Linie mit gleichen Abständen; Hell- und Dunkelmodus.

## 1.6.1
- Glas: GDI+-Text ohne Umbruch (Kommen/Gehen eine Zeile); Messung und Zeichnen mit demselben Renderer; Platzhalterzeit `-:--:--` statt En-Dash.
- Glas: kein Sekunden-Vollfenster-Flicker mehr – Offscreen-Puffer (32bpp), `WM_ERASEBKGND` unterdrückt, Tick invalidiert nur die Uhr; Acrylic-Flags für sichtbaren Blur.
- Akzentfarbe-Popup: Glas-Design mit Fluent-Toggle und Akzent-Slider (kein Standard-CheckBox/TrackBar).
- Dialog „Arbeit starten“: Fluent-Zeitfeld (HH:MM, Chips Jetzt/−15/−30), themed Projekt-Dropdown mit Suche/Tooltip, Akzent-„Starten“ und dezentes „Abbrechen“, dunkle Titelleiste im Dark Mode.

## 1.6.0
- Kommen öffnet den Dialog „Arbeit starten“ (wie Lupax): Startzeit vorgefüllt mit jetzt, optional Projekt (Dispositionen-Autofill bzw. Kein Projekt); Enter/Starten, Esc/Abbrechen.
- Projektliste wie die Web-App (`GET …/staffs/current/projects/date/…`); gewähltes Projekt im POST als `entry.project`. Ohne Projekte entfällt das Feld.
- Kleiner Uhr-Button und Menüpunkt „Kommen mit Startzeit …“ entfernt (im Dialog aufgegangen). Gehen und Pause bleiben Ein-Klick.

## 1.5.1
- Glas-Design repariert: Client bleibt schwarz/transparent, damit Acrylic den Desktop wirklich unscharf zeigt (kein opaker Grau-Wash mehr); Double-Buffering bei Glas aus; Text per GDI+-AntiAlias.
- Intensität 100 % deutlich transparenter (hell und dunkel); Karten/Wochenzeilen etwas deckender für Lesbarkeit.
- Glas nur noch im Akzentfarben-Popup und unter Tray „Akzentfarbe → Glas-Design …“ (kein separates Kopf-Icon / Tray-Eintrag).

## 1.5.0
- Glas-Design: sichtbarer Acrylic-Blur für das Mini-Fenster (nicht Mica), Intensität 0–100 % (0 = deckend wie bisher).
- Steuerung per Kopf-Icon (Flyout mit Ein/Aus und Slider), Tray „Glas-Design …“ und im Akzentfarben-Bereich (Popup und Untermenü); alle Stellen teilen sich `GlassIntensity` und aktualisieren live.
- Fallback ohne Transparenzeffekte/API: Fenster bleibt deckend, Hinweis im Flyout.

## 1.4.0
- Akzentfarbe wählbar (Kopf-Icon und Tray-Menü): Presets, Windows-Akzent oder eigene Farbe; sofort überall wirksam, in settings.json gespeichert.

## 1.3.2
- Heutige Wochenzeile wieder wie in 1.3.0: farbiger linker Akzentstreifen und Zeilenhintergrund.
- Große Buttons (Kommen/Gehen, Pause/Weiter) wieder mit den Glyphen aus 1.2.6; Icon und Text zentriert als Gruppe.

## 1.3.1
- Kein Mica/Backdrop mehr: wieder klarer, deckender Theme-Hintergrund.
- Keine Tages-Balken mehr in der Wochenliste.

## 1.3.0
- Windows-11-Look: abgerundete Ecken, Akzentfarbe für Buttons und Fortschritt.
- Tagesfortschritt unter der Live-Zeit (Soll aus API oder Einstellung „Soll-Arbeitszeit“, Standard 8 h); ab 100 % Überstundenfarbe.
- Kompaktmodus mit sanfter Höhenanimation (Oberkante fest); Hover/Pressed mit Akzent; Fluent-Icons.
- Tray-Symbol mit Fortschrittsring (max. 1×/min neu, ohne GDI-Lecks).

## 1.2.6
- Laufende Buchung in der Wochenansicht als „seit HH:mm“ statt „HH:mm–…“.
- Nach Gehen erscheint die Endzeit sofort in der Wochenzeile (Cache-Patch, ohne auf den 60‑s-Refresh zu warten).

## 1.2.5
- Ohne Anheften kein Auto-Hide mehr: das Fenster bleibt stehen und geht nur hinter andere Fenster.
- „Immer im Vordergrund“ steuert nur TopMost. Tray-Linksklick blendet das Vordergrundfenster aus bzw. holt es nach vorne.

## 1.2.4
- Fenster merkt sich die gezogene Position (auch ohne „Immer im Vordergrund“) und öffnet dort wieder – auch nach Neustart und auf dem zweiten Monitor.
- Nur wenn der Monitor weg ist, erscheint das Fenster wieder unten rechts am Hauptbildschirm; sonst wird bei Randüberschreitung nur geklemmt.

## 1.2.3
- Update-Popup zeigt die echten Changelog-Punkte statt eines GitHub-Links.
- Release-Workflow übernimmt den Abschnitt aus CHANGELOG.md als Release-Text.

## 1.2.2
- Stempelstatus steht farbig in der Kopfzeile neben „LUPAX“.
- Kontostand groß und zentriert über der Wochenliste; im Kompaktmodus ausgeblendet.
- Kein „seit …“ mehr im Mini-Fenster.

## 1.2.1
- Beim Umschalten des Kompaktmodus bleibt die Oberkante des Fensters stehen (nur Höhe ändert sich nach unten).

## 1.2.0
- Kompaktmodus: Wochenansicht ausblenden (Pfeil im Fenster oder Tray-Menü); Einstellung in settings.json.
- Wochenansicht Mo–So inkl. leerer Wochenend-Zeilen; Wochensumme zählt Samstag und Sonntag mit.

## 1.1.0
- Erste öffentliche Release-Version mit Tray, Mini-Fenster, Pause, Startzeit und GitHub-Updates.
