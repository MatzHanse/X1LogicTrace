# X1 Logik Trace

Logikbausteine eines **Gira X1** live beobachten – ohne GPA-Simulator, direkt am laufenden Gerät:

- **Tabelle**: alle Logikblätter, Bausteine, Ein- und Ausgänge mit aktuellem Wert, Verbindung und letzter Ausführung. Geänderte Werte leuchten kurz orange; „nur geänderte“ zeigt alles, was sich seit dem Start bewegt hat.
- **Logikblatt**: das Blatt als Funktionsplan mit den Live-Werten an jedem Anschluss.
  - *Mit GPA-Projekt* („GPA-Projekt laden …“, Export *.gpa aus dem GPA): Positionen und Linien wie im Logikeditor.
  - *Ohne GPA-Projekt*: automatisch aus den Verbindungen angeordnet (Signalfluss von links nach rechts).
- **Trace** wie im TIA Portal: Bool-Signale als Rechteckspur, Zahlen als Kurve, Text mit Wertwechseln; Cursor mit Werten zum Zeitpunkt, Zoom, Zurückblättern, CSV-Export für Excel. Aufgezeichnet wird ab „Beobachten“ jede Änderung aller Anschlüsse – auch später hinzugefügte Signale zeigen ihren Verlauf seit dem Start.

## English

Watch the logic blocks of a **Gira X1** live, read-only, directly on the running device: a table of all sheets, blocks, inputs and outputs with their current values; each logic sheet as a function block diagram with live values (drawn like the GPA logic editor when you load a GPA project export, otherwise laid out automatically); and a TIA-Portal-style trace with two measurement cursors (Δt, Δ value) and CSV export.

Switch the user interface language with **“DE · EN”** at the top right (the app restarts; enter the password again – it is never saved). On first start the Windows language is used.

Requirements: Windows 10/11 with .NET Framework 4.8, a Gira X1 on the network, and the user/password of the X1 device page (`http://<X1 IP>/logic`). The tool only sends read commands to the X1 (sign-in, read logic page, sign-out). It is not affiliated with Gira. MIT License.

## Voraussetzungen

- Windows 10/11 (.NET Framework 4.8 ist dort schon dabei)
- Gira X1 im Netz, Benutzer und Passwort der X1-Geräteseite (`http://<IP des X1>/logic`)

## Bedienung

1. `X1LogicTrace.exe` starten (keine Installation).
2. Host/IP, Benutzer, Passwort eintragen → **Beobachten** (oder Enter im Passwortfeld).
3. Ansicht **Tabelle** oder **Logikblatt**, Blatt wählen.
4. Signale in den Trace: Rechtsklick auf einen Anschluss oder Baustein im Logikblatt bzw. auf Tabellenzeilen – oder „Alle Signale ins Trace“.

Logikblatt: Mausrad = Zoom, Ziehen = verschieben, „Einpassen“, Doppelklick auf einen Baustein = in der Tabelle zeigen (und umgekehrt).
Trace: Mausrad = Zeit zoomen, Ziehen = zurückblättern, „⏸ Anhalten“ / „▶ Live“, Rechtsklick auf eine Spur = entfernen/verschieben. Im Live-Betrieb wächst die Zeitachse mit der Aufzeichnung (ab 6 s bis zum eingestellten Zeitfenster).

**Messlinien:** Doppelklick in den Trace setzt Messlinie ①, der zweite ②, jeder weitere versetzt die nähere. Die Linien lassen sich ziehen und rasten an Wertänderungen ein (mit Alt frei). Oben steht Δt, in der Legende je Spur „① Wert → ② Wert“, Δ (Zahlen, mit Min/Max dazwischen) bzw. Anzahl Flanken/Wechsel. Rechtsklick → „Messlinie ① / ② hier setzen“ / „Messlinien entfernen“, Esc entfernt sie.

**Sprache:** Schalter „DE · EN“ oben rechts; die Wahl wird gemerkt, das Programm startet dafür neu (Passwort neu eingeben). Beim ersten Start gilt die Windows-Sprache. Im englischen CSV-Export: Komma als Trenner, Punkt als Dezimalzeichen.

Inaktive Blätter (im GPA-Projekt) und Blätter, die der X1 nicht meldet, sind in der Blattliste grau markiert.

**Logik im X1 geändert, GPA-Projekt noch alt:** Passt die Zeichnung aus dem GPA-Projekt nicht mehr zum Blatt auf dem X1 (Bausteine dazu/weg/anderer Typ), wird das Blatt automatisch aus den Live-Daten angeordnet und mit „im X1 geändert“ markiert. Notizen und umbenannte Gruppenadressen zählen nicht als Änderung. Für die Original-Zeichnung das GPA-Projekt neu exportieren und laden.

**Während eine Logikänderung übertragen wird** (oder der X1 neu startet) antwortet er kurz nicht: Die Beobachtung läuft weiter, versucht es erneut (Lücke im Trace) und baut die Verbindung neu auf. Hat der X1 die Bausteine danach neu durchnummeriert, wandern die Trace-Signale samt Verlauf zum Baustein mit gleichem Namen und Anschluss. Abgebrochen wird nur bei falschen Zugangsdaten.

## Wie es funktioniert

Das Programm macht dasselbe wie die X1-Webseite im Browser:

- `POST http://<X1>/webservice` mit `{"command":"getLogicEnginePage"}` → JSON mit allen Blättern, Bausteinen und Werten.
- Anmeldung: Salt vom X1 holen, Passwort per SHA-256 hashen, nur das daraus gebildete Token senden. Das Passwort selbst geht nie über die Leitung.

Es werden ausschließlich lesende Befehle gesendet – das Programm kann am X1 nichts ändern, nichts auslösen und nicht neu starten.

**Grenzen**

- Der X1 liefert bei jeder Abfrage die komplette Logikübersicht (bei ~370 Bausteinen etwa 280 kB) und braucht dafür 1–2 s. Abfrageintervall daher mindestens 2 s, sinnvoll 5–8 s (die Webseite selbst fragt alle 8 s).
- Die zeitliche Auflösung ist das Abfrageintervall: Impulse, die kürzer sind als ein Intervall, sind nicht sichtbar.
- Ohne GPA-Projekt (automatische Anordnung): Der X1 nennt Verbindungen nur als Text „Name – Anschluss“. Bei gleichnamigen Bausteinen wird der nächstgelegene in der X1-Reihenfolge genommen (der X1 listet eine Kette am Stück).
- Hat ein Anschluss mehrere Verbindungen, nennt der X1 sie nicht (leerer Text). Wo die Gegenseite sie nennt, wird gezeichnet; sonst steht am Anschluss „⋯“ statt einer geratenen Linie.
- Konverter (z. B. Inverter direkt am Anschluss) meldet der X1 als eigene Bausteine – ohne GPA-Projekt erscheinen sie als Kasten; Notizen (ohne Text/Position) werden dann nicht gezeichnet.
- Linienfarbe: grün = true, grau = false, blau = Zahl/Text. Sitzt ein Konverter am Anschluss (GPA „NG“), gilt der Wert dahinter.

## Änderungen

**1.2.0**
- Oberfläche Deutsch / Englisch umschaltbar
- Farbschema in Blautönen (statt Grün); „true“ bleibt grün

**1.1.0**
- Logikblatt: Linienfarbe hinter einem Konverter (Inverter) richtig
- Automatische Anordnung: gleichnamige Bausteine nicht mehr über Kreuz verbunden; fehlende Anschlüsse ergänzt; „⋯“ für Verbindungen, die der X1 nicht nennt; Datenpunkt-Aktionen direkt hinter ihrer Quelle
- GPA-Zeichnung veraltet (Logik im X1 geändert) → automatische Anordnung mit Hinweis „im X1 geändert“; umbenannte Bausteine bekommen Live-Werte
- Trace hängt nicht mehr nach einer Logikänderung im X1 (Signale wandern bei neuer Nummerierung mit, auch gemerkte)
- Beobachtung bricht bei kurzem Ausfall des X1 nicht ab, Verbindung wird neu aufgebaut
- Trace: Messlinien ①/② mit Δt und Δ-Werten, mitwachsende Zeitachse, Zahlen mit Komma

**1.0.0** – erste Fassung

## Datenschutz

- Das **Passwort wird nicht gespeichert**.
- `X1LogicTrace.ini` neben der EXE (oder unter `%LocalAppData%\X1LogicTrace`, falls der Ordner schreibgeschützt ist) enthält nur: Host, Benutzer, Intervall, Pfad zum GPA-Projekt, gewählte Trace-Signale und Fenstereinstellungen.
- Eingänge von Bausteinen mit Passwort/Token im Namen (z. B. FRITZ!Box-Passwort) werden in Tabelle, Logikblatt, Trace und „Rohdaten speichern“ maskiert. Achtung: die X1-Webseite selbst zeigt sie im Klartext.
- Aus dem GPA-Projekt werden nur Positionen, Namen und Verbindungen gelesen – keine Parameterwerte.

## Bauen

Visual Studio 2019/2022: `X1LogicTrace.sln` öffnen, bauen. Keine NuGet-Pakete. Tests: Projekt `X1LogicTrace.Tests` starten (Konsole); optional Umgebungsvariable `X1_GPA_SAMPLE` = Pfad zu einem echten GPA-Export.

## Lizenz

MIT – siehe [LICENSE](LICENSE).

## Hinweise

- Kein offizielles Produkt von Gira. „Gira“ und „Gira X1“ sind Marken der Gira Giersiepen GmbH & Co. KG; sie werden hier nur genannt, um das unterstützte Gerät zu beschreiben.
- Das Programm nutzt dieselbe Schnittstelle wie die Webseite des X1 und sendet nur lesende Befehle. Nutzung auf eigene Gefahr (siehe Lizenz).
- Bitte keine eigenen GPA-Exporte (`*.gpa`), Rohdaten oder Trace-Dateien in Issues hochladen: Sie können Gruppenadressen, Namen und – im GPA-Export – Passwörter enthalten. Die `.gitignore` schließt sie aus.
