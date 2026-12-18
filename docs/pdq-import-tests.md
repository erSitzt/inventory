# PDQ-Import: offene Tests

Plan und Hintergründe: [pdq-import.md](pdq-import.md). Erledigtes abhaken (`[x]`) und Auffälligkeiten darunter notieren.

Die Testdatenbank ohne Pakete liegt als Sicherung unter `~/.local/share/Inventory/backups/inventory-before-pdq-reset.db` (WSL-Entwicklungsserver). Echte Exporte und Datenbank-Kopien nicht ins Repository legen.

## Im Browser (geht auch mit dem Entwicklungsserver unter WSL)

- [ ] Import des XML-Exports: Vorschau, Import, Zusammenfassung am Ende.
- [ ] Import der Datenbank-Kopie (19 MB): Hochladen, Vorschau, Import, Zusammenfassung am Ende.
- [ ] Fortschritt: beim Importieren ersetzt die Anzeige „Wird importiert …“ die Vorschau, der Dialog lässt sich nicht schließen.
- [ ] Baum der Vorschau mit ~400 Paketen: Ordner-Häkchen (alle/keine/teilweise), Tooltips mit Warnungen, Bedienbarkeit.
- [ ] Namenskonflikte: Umbenennen (Vorschlag „Name (2)“, änderbar), Ersetzen, Überspringen, „für alle“.
- [ ] Treffer in der Paketbibliothek: Stichproben, ob die Vorschläge passen; Vorschläge sind nie vorgewählt; erst Einschalten importiert das Bibliothekspaket statt aller PDQ-Schritte. Pakete aus der Bibliothek kommen mit deren eigener Freigabe.
- [x] Eingebettete Pakete (z. B. .NET Framework, VC++ Runtime) bekommen ebenfalls einen Vorschlag aus der Paketbibliothek (winget): Stichproben, ob Treffer passen und ob Fehltreffer auftreten.
  - 2026-12-04 mit der Datenbank-Kopie: 34 Vorschläge, alle plausibel („Mozilla Firefox“ → „Mozilla Firefox (de)“ prüfen). Kein Treffer für eingebettete Laufzeiten (.NET Framework, VC++ Runtime, .NET Desktop Runtime): ihre winget-Namen weichen ab („… Redistributable“).
  - Danach verschärft: nur noch gleicher Name nach Entfernen von Version, Klammerzusätzen und Wörtern wie „64bit“, „Enterprise“. Dadurch fallen Fehltreffer weg („WinRAR Lizenz“ → WinRAR, „Citrix Workspace App … NICHT DEN INSTALLUSER AENDERN“), aber auch „Webex Meetings“, „TeamViewer 15“, „KeePass Password Safe“.
- [ ] Nicht auflösbare verschachtelte Pakete (z. B. „Microsoft .NET Framework 4.6.1“, das doppelte „Moeschler\Neustart“ beim XML): Schritt entfällt, Hinweis im Ergebnis.
- [ ] Bricht ein Schritt beim Anlegen ab, bleibt das Paket mit den Schritten davor bestehen; der Fehler steht im Ergebnis.
- [ ] Paketliste: Ordnerspalte, Umschalten Liste/Baum, Ansicht und zugeklappte Ordner bleiben nach Neuladen erhalten.
- [ ] Paketseite: Feld „Ordner“ speichern (Ebenen mit `\`, `/` wird umgewandelt).
- [ ] Ersetzen und „Vorigen Stand wiederherstellen“: alter Stand zurück, aber nicht freigegeben; kopierte Dateien bleiben (die Rückfrage weist darauf hin); nach erneuter Freigabe verschwindet die Möglichkeit.
- [ ] Die 2 Pakete, die sich zwischen XML-Export und Datenbank unterscheiden (älterer Export?).
- [x] „Welche Pakete sind noch installiert?“ mit dem XML-Export und PDQ Inventory (hochgeladen, verkleinert): 675 Rechner, 91 Pakete installiert, 133 nicht installiert, 163 nicht prüfbar; „Nur installierte Pakete auswählen“ lässt 264 von 387 ausgewählt (eingebettete Pakete bleiben). Geprüft 2026-12-09.
  - Unscharf, im Tooltip sichtbar: „Winget“ ← „Winget-AutoUpdate“, „Microsoft .NET Framework 4.8“ ← „.NET Framework 4.5.1 SDK“, SAP-GUI-Pakete zählen alle SAP-GUI-Versionen.
  - Offen: mit Scans von Inventory statt PDQ Inventory (die WSL-Testdatenbank hat keine echten Scans).
- [ ] Stichproben der 101 Betriebssystem-Bedingungen ohne Trennung Client/Server: passt der Versionsbereich?

## Nur mit einem Server unter Windows

Der Entwicklungsserver unter WSL/Linux erreicht `\\SRV-PDQ\…` und `\\srv-nas\…` nicht; dort meldet der Import beim Kopieren nur Fehler.

- [ ] „Vom PDQ-Server holen“ mit hinterlegten Zugangsdaten: neueste Sicherung aus `C$\ProgramData\Admin Arsenal\PDQ Deploy\Backups` wird gelesen; danach „PDQ Inventory vom selben Server einbeziehen“ beim Prüfen. Nur für Administratoren sichtbar. Prüfen: Fehlermeldung bei falschen Zugangsdaten, bei fehlender oder komprimierter Sicherung; keine Reste im Temp-Ordner des Servers.
- [ ] Option „Installer in das Paket-Repository kopieren“ (XML mit `$(Repository)` und Datenbank-Kopie):
  - Das Serverkonto braucht Leserechte auf der Freigabe (`\\SRV-PDQ\C$` erlaubt Dienstkonten meist nicht).
  - Kopiert werden Installer mit .msi/.msp/.msu/.exe/.bat/.cmd/.ps1, ihre Zusatzdateien und File-Copy-Quellen; bei „Gesamtes Verzeichnis einschließen“ (29 Schritte) der ganze Ordner – Platzbedarf und Dauer beobachten.
  - Paketseite: Dateien liegen im Paket; der Schritt ist eine Installation statt eines Befehls.

## Auf echten Zielrechnern (Verteilung)

- [ ] Installer direkt von der Freigabe (ohne Kopieren): Leserechte der Computerkonten auf `\\srv-nas`, `\\SRV-PDQ\C$` u. a.
- [ ] Zusatzdateien (`Files`): findet msiexec `TRANSFORMS=…mst` im Arbeitsverzeichnis – sowohl beim Start von der Freigabe als auch nach dem Kopieren ins Paket?
- [ ] Mehrzeilige Befehle (als temporäre `.cmd`): Umlaute (OEM-Codepage), Exitcode, Aufräumen der Datei.
- [ ] Message-Schritt über `msg.exe`: als System, ohne angemeldeten Benutzer, auf Windows Home (gibt es dort nicht).
- [ ] Installer-Endungen `.reg`, `.vbs`, `.appxbundle` und `.exe` mit Parametern.
