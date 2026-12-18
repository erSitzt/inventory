# Plan: Pakete aus PDQ Deploy importieren

Ziel: vorhandene PDQ-Deploy-Pakete aus dem XML-Export als `Package` mit `PackageStep`s übernehmen, damit niemand sie von Hand nachbauen muss.

Grundlage ist ein echter Export: PDQ Deploy 20.2.31.0 mit 387 Paketen, 45 Ordnern, 14 Ziellisten und 914 Schritten.

## Mögliche Quellen

| Weg | Was | Vorteil | Nachteil |
|---|---|---|---|
| XML-Export (GUI oder `PDQDeploy ExportPackages`) | Offizielles Austauschformat, das PDQ selbst wieder importiert | Dokumentiert, stabil über Versionen hinweg (`MinimumVersion="18.0"`), keine Zugangsdaten, kein Zugriff auf den Server | Ohne Paket-IDs; CLI-Export nur mit Enterprise-Lizenz |
| `Database.db` (SQLite, `%ProgramData%\Admin Arsenal\PDQ Deploy`) | Alle Daten: Pakete, Ordner, Variablen, Zeitpläne, Credentials | Echte IDs, also eindeutige verschachtelte Pakete; benutzerdefinierte Variablen | Schema undokumentiert und je Version anders; Lesen nur aus einer Kopie oder einem Backup (Sperren); enthält verschlüsselte Credentials, die nicht angefasst werden sollen |
| `PDQDeploy ExportVariables` | Benutzerdefinierte Variablen als XML | Löst `$(…)` außer `$(Repository)` auf | Im Export kommt bisher nur `$(Repository)` vor, wird also nicht gebraucht |

Was beim Import fehlt (Registry-Wertvergleich, Trennung Client/Server, „Stop Deployment with Success“), fehlt in Inventory, nicht in der Quelle. Eine andere Quelle ändert daran nichts.

### Abgleich mit einer echten `Database.db` (20.2.31.0)

- Tabellen: `Packages` → `PackageDefinitions` → `PackageSteps` (`StepType`, `Sequence`, `ErrorMode`, `RunAs`, `IsEnabled`). Dazu je Typ eine Tabelle `InstallSteps`, `CommandSteps`, `PowerShellSteps`, `FileCopySteps`, `NestedPackageSteps`, `SleepSteps`, `RebootSteps`, `MessageSteps`. Bedingungen stehen in `PackageStepConditions` und je Typ in `PackageStepConditionOperatingSystem|Registry|File|LoggedOnUser|Collection|PowerShellVersion`. Die Werte haben dieselbe Schreibweise wie im XML.
- Der Inhalt ist derselbe: Unter `Packages\` liegen 387 Pakete mit identischen Schrittzahlen. Dazu kommen 352 Pakete in `Auto Download Archive` (alte Bibliotheksversionen, nicht relevant) und 1 Paket unter `Private Packages`.
- Was nur die Datenbank liefert:
  - echte `PackageId`. Damit wird das doppelte `Packages\Moeschler\Neustart` (824 und 875) eindeutig. Das fehlende verschachtelte Ziel fehlt auch hier.
  - der Wert von `$(Repository)` in `SystemVariables` (`\\SRV-PDQ\C$\…\Repository`)
  - benutzerdefinierte Variablen (2, beide leer)
- Korrektur zum XML: `Files` (zusätzliche Dateien wie `.mst`/`.iss`, 15 Install-Schritte) und die Bedingung `PowerShellVersion` (2×) stehen auch im XML, als Text. Sie müssen ebenfalls übernommen werden.

Entscheidung: Beide Quellen werden angeboten, jede für sich allein nutzbar. Der Nutzer lädt entweder den XML-Export oder die Datenbank-Kopie hoch, nicht beide.

- **XML-Export:** Standardweg. `$(Repository)` gibt der Nutzer an. Verschachtelte Pakete werden über den Pfad aufgelöst.
- **Datenbank-Kopie:** Die Datei `Database.db` aus einem Backup wird hochgeladen. Sie wird nur lesend geöffnet, mit `Microsoft.Data.Sqlite` (schon vorhanden über EF Core), und danach gelöscht. Verschachtelte Pakete werden über `PackageId` aufgelöst, `$(Repository)` kommt aus `SystemVariables`. Gelesen werden nur die Tabellen für Pakete, Schritte, Bedingungen, Ordner und Variablen, niemals `Credentials`. Vor dem Lesen wird die Version in `DatabaseInfo` geprüft; bei einer unbekannten Schemaversion gibt es eine Warnung.

Beide Leser erzeugen dasselbe Zwischenmodell. Zuordnung, Vorschau und Anlegen gibt es nur einmal.

## Aufbau des Exports

```
<AdminArsenal.Export Code="PDQDeploy" Version="20.2.31.0" MinimumVersion="18.0">   (UTF-8 mit BOM, CRLF)
  <Folder>                       Id, ParentId, Name, Path, Children (type="list")
    <Children> Folder | Package | TargetList …
  <Package>                      Name, Path ("Packages\Ordner\Name"), Description, Version, FolderId,
                                 LibraryPackageId (gesetzt = PDQ-Bibliothekspaket)
    <PackageDefinition>          Conditions, RunAs, Timeout (Minuten), UseCustomTimeout, ScanAfterDeployment, CopyMode
      <Steps> InstallStep | CommandStep | PowerShellStep | FileCopyStep | NestedPackageStep
              | SleepStep | RebootStep | MessageStep
```

Gemeinsame Felder in jedem Schritt: `Title`, `TypeName`, `IsEnabled`, `ErrorMode`, `RunAs`, `Conditions`, `IsPreStep`/`IsPostStep`.

Wichtige Eigenheiten:

- Werte stehen entweder als Text (`<Name>x</Name>`) oder im Attribut `value` (`<IsEnabled value="true" />`). `value="null"` bedeutet „geerbt“ bzw. nicht gesetzt.
- Pakete haben keine eigene Id. Verschachtelte Pakete verweisen mit `TargetPackageId` auf eine Id, die im Export nicht vorkommt. Auflösen geht nur über `TargetPackagePath`, also den `Path` des Pakets.
- `Path` ist nicht eindeutig: `Packages\Moeschler\Neustart` kommt zweimal vor. Ein verschachteltes Ziel fehlt ganz (`…\Microsoft .NET Framework 4.6.1`).
- `Name` ist nicht eindeutig: 376 Namen für 387 Pakete.
- Die Ordner geben eine Struktur vor, die Inventory-Pakete nicht kennen.

## Zuordnung der Schritte

| PDQ (Anzahl) | Inventory | Felder |
|---|---|---|
| Install (341) | `Install`; `Uninstall` bei `MsiOperation=Uninstall` (3) | `FileName` → `File`/`SourcePath`, `Parameters` → `Arguments`, `SuccessCodes` „0,1641,3010“ → Liste. `CustomCommandLine` (1×) → `Command`. `IncludeDirectory=true` (29×) bedeutet, dass der ganze Ordner mitkommt. `Files` (Text, je Zeile eine Zusatzdatei wie `.mst`/`.iss`) sind weitere Dateien, die mitkommen müssen |
| PowerShell (247) | `PowerShell` | `Script`, `SuccessCodes` |
| Command (164) | `Command` | `Command` → `Script`, `SuccessCodes` |
| FileCopy (66) | `FileCopy` | `Source` → `SourcePath`/`File`, `Target` → `Destination`. `Mode=Folder` mit `CopyAllFiles`/`IncludeSubFolders`/`FilePatternsText`: prüfen, ob `FileCopy` Ordner und Muster kann, sonst Warnung |
| NestedPackage (65) | `NestedPackageId` | über `TargetPackagePath` (siehe oben) |
| Sleep (18) | `Sleep` | `Seconds` |
| Reboot (10) | `Reboot` | `Message` → `Script`. `ShutdownOnly` wird nicht abgebildet, Warnung |
| Message (3) | `PowerShell` | `msg.exe * /TIME:<ShowForSeconds> "<Message>"`, mit `RunAs=System`. `WaitForUser=true` wird zu `/W`, Hinweis im Bericht |

- Deaktivierte Schritte (65×, `IsEnabled=false`) werden übersprungen.
- `IsPostStep=true` (1×) wird ans Ende gestellt und bekommt eine Warnung.
- `ErrorMode`: `StopDeploymentFail` bedeutet Abbruch (Standard), `Continue` setzt `ContinueOnError`. `StopDeploymentSuccess` (6×) hat keine Entsprechung, dafür gibt es eine Warnung.
- `RunAs`: `null` erbt vom Paket. Paketweit gilt `null` = Deploy-User, was `System` entspricht. `LocalSystem` wird `System`, `LoggedOnUser` wird `LoggedOnUser`. `Admin` und `AdminOnDesktop` (Deploy-User) werden `System`, mit einem Hinweis auf `CredentialsUser`.
- Paket: `ScanAfterDeployment` kommt nur 3× vor, ist immer `false` und wird ignoriert. `Timeout` (in Minuten) wird nur bei `UseCustomTimeout=true` als `TimeoutSeconds` auf jeden Schritt übernommen.

## Bedingungen (`PackageStepCondition`, je Schritt und paketweit)

Jede Bedingungsliste enthält immer drei Standardeinträge (`OperatingSystem`, `LoggedOnUser`, `Collection`). Wenn sie auf „alle“ stehen, entsteht keine Bedingung.

| TypeName | Werte im Export | Inventory |
|---|---|---|
| OperatingSystem | `Architecture`: Both / Bits64 / Bits32 / „All, ArmAware“ | `Architecture` x64 / x86 / leer |
| | `Version`: All oder Liste wie „Windows10, Server2016, …, Windows11“ (~95 Fälle) | Zusammenhängende Spanne → `MinOsVersion`/`BelowOsVersion` (Windows7 = 6.1, Windows8 = 6.2, Windows81 = 6.3, Windows10 = 10.0, Windows11 = 10.0.22000). Client und Server lassen sich nicht trennen, das gibt eine Warnung |
| LoggedOnUser | `AlwaysRun` / `LoggedOnUser` (6×) | – / `UserLoggedOn=true` |
| Collection | im Export immer `None` | ignorieren. Sonst Warnung, weil PDQ-Inventory-Collections fehlen |
| Registry (11) | `Hive`+`Key`, `ConditionMode` Exists/DoesNotExist, teils Wertvergleich (`ValueName`, `ValueCompare`, `Value`) | `RegistryKeyExists`/`Missing` (`HKEY_LOCAL_MACHINE` → `HKLM`). Wertvergleiche (6×) sind nicht abbildbar: Warnung, nur die Schlüsselprüfung bleibt. `Key` beginnt einmal mit `Computer\HKEY_…` und muss bereinigt werden |
| File (9) | `Directory`+`Filename`, `FileConditionMode`; Versionsvergleiche immer `NoMatch` | `FileExists`/`FileMissing` = Directory\Filename |

Paketweite Bedingungen werden auf jeden Schritt übertragen und mit dessen eigenen Bedingungen zusammengeführt. Gibt es auf beiden Ebenen dasselbe Feld, gilt das des Schritts, und es gibt eine Warnung.

## Dateien und Pfade

- Variablen: Im Export kommt nur `$(Repository)` vor (275×). Der Importdialog fragt den UNC-Pfad dazu ab.
- `FileName`/`Source` beginnen mit `$(Repository)\` (225×) oder direkt mit UNC (`\\srv-nas\setups\…` u. a., ~100×). Endungen: exe 178, msi 92, ps1 45, reg 14, msp 5, msu/vbs/bat je 2, appxbundle 1.
- Für den ersten Schritt reicht, alles als `SourcePath` (UNC) zu übernehmen. Dann läuft nichts über den Server, und es muss nichts hochgeladen werden. Ob die Dateien später ins Paket-Repository kopiert werden, entscheiden wir separat.
- Zu prüfen: Kann der `Install`-Schritt eine Quelle über `SourcePath` nutzen, oder nur `FileCopy`? Wenn nicht, ist das die erste Erweiterung.
- Die Typen `.ps1`, `.reg`, `.vbs`, `.bat` und `.appxbundle` in Install-Schritten brauchen eigene Aufrufe, z. B. `.reg` → `reg import`. Prüfen, was der Runner bei `Install` je Endung tut.

## Umsetzung

Stand Schritt 1 (`PdqImporter` in `Inventory.Core/Pdq`, `PdqDatabaseReader` in `Inventory.Data/Services`):

- Der Datenbank-Leser baut aus den Tabellen denselben XML-Aufbau wie der Export; die Spaltennamen entsprechen den Elementnamen. Ein Zwischenmodell entfällt.
- Der Install-Schritt des Runners kann nur Dateien aus dem Paket starten. Deshalb werden PDQ-Installationen zu `Command`-Schritten, die den Installer direkt von der Freigabe starten (msiexec/wusa/reg import/cscript … je Endung). Das Computerkonto braucht Leserechte auf der Freigabe.
- `Files` kopiert der Schritt vorher selbst ins Arbeitsverzeichnis.
- Ins Paket kopierte Installer starten in ihrem eigenen Ordner (`StartInFileFolder`, nur für importierte Schritte gesetzt); liegt eine Zusatzdatei außerhalb des Repositorys, bleibt der ganze Schritt auf der Freigabe. Mit *Include Entire Directory* startet ein Schritt von der Freigabe per `pushd` im Ordner des Installers.
- Mehrzeilige Befehle (54 von 164) laufen in PDQ als Batchdatei; `cmd /c` nimmt nur eine Zeile. Sie werden zu PowerShell-Schritten, die eine temporäre `.cmd` schreiben und ausführen.
- Geprüft mit dem echten Export und der Datenbank: beide liefern dieselben 387 Pakete mit 849 Schritten (die Datenbank zusätzlich 1 privates Paket).


1. **Zwischenmodell** `PdqPackage` (Pfad, Schritte, Bedingungen, Ziel-ID bzw. Zielpfad bei verschachtelten Paketen) mit zwei Lesern:
   - `PdqXmlReader` mit `System.Xml.Linq` in `Inventory.Core`
   - `PdqDatabaseReader` mit `Microsoft.Data.Sqlite`, nur lesend, in `Inventory.Data` (dort ist SQLite schon referenziert)
2. **`PdqMapper`:** Zwischenmodell → `Package` + Steps + Warnungen. Die Zuordnung steht in den Tabellen oben und gilt für beide Quellen.
3. **Paketordner:** `Package.Folder` als Pfad-Text (`Bühring\Logging`), ohne Ordnertabelle. Der Baum entsteht aus dem Pfad, Zirkel sind dabei unmöglich. Die Paketliste bekommt eine umschaltbare Baumansicht wie die Sammlungen im Branch `feature/collection-tree-view` (Liste bleibt Standard, Ansicht und zugeklappte Knoten pro Browser gemerkt). Das erfordert eine Migration. Ist der Branch bis dahin in `main`, wird seine Baumkomponente wiederverwendet.
4. **Knopf „Aus PDQ importieren“** auf der Paketseite öffnet den Dialog `ImportPdqDialog` (Muster wie `ImportAssetsDialog`, breit bzw. Vollbild wegen der langen Vorschau):
   1. Datei hochladen: `.xml` oder `.db`; die Quelle wird an der Datei erkannt, nicht extra gewählt
   2. Nur bei XML zusätzlich `$(Repository)` angeben
   3. Vorschau als Baum nach PDQ-Ordnern mit Schrittanzahl und Warnungen, Auswahl per Checkbox
   4. Bei Namenskollision (mit bestehenden oder im selben Import doppelten Paketen) je Paket wählen: **Umbenennen** (Vorschlag „Name (2)“, editierbar), **Ersetzen** oder **Überspringen**. Dazu gibt es „für alle übernehmen“.
   5. Import
   - Die Pakete werden nicht freigegeben (`ApprovedUtc = null`).
   - **Ersetzen** überschreibt Schritte und Erkennung des bestehenden Pakets und behält seine Id. So bleiben Zeitpläne, Verweise aus verschachtelten Paketen und die Historie erhalten. Die Freigabe fällt dabei weg, wie bei jeder Änderung.
   - Pakete aus der Bibliothek (`CatalogId` gesetzt) werden nicht ersetzt. Dort sind nur Umbenennen oder Überspringen möglich.
   - **Schattenkopie beim Ersetzen:** Vor dem Überschreiben werden die bisherige Definition (Name, Version, Beschreibung, Ordner, Schritte, Voraussetzungen, Erkennung, Benutzerhinweis, Freigabe) als JSON in `Package.ReplacedDefinition` mit `ReplacedUtc` gesichert. „Ersetzen rückgängig“ auf der Paketseite stellt diesen Stand wieder her, aber ohne Freigabe: Die Dateien sind nicht Teil der Kopie und können sich durch den Import geändert haben. Ergäbe der alte Stand einen Kreis, weil inzwischen ein anderes Paket dieses einbettet, wird nichts geändert. Mit der erneuten Freigabe wird die Kopie gelöscht. Es gibt nur eine Kopie pro Paket; ein zweites Ersetzen vor der Freigabe behält die älteste, also die zuletzt freigegebene. Dateien im Paket-Repository bleiben beim Ersetzen unberührt (außer der Import kopiert Installer hinein), deshalb sichert die Kopie nur die Datenbankfelder.
6. **PDQ-Bibliothekspakete** (`LibraryPackageId` gesetzt, 77 im Export): In der Vorschau wird je Paket über `CatalogService.SearchAsync` (Name, ggf. Hersteller aus `LibraryVendors` der Datenbank) ein Treffer in der eigenen Bibliothek vorgeschlagen, aber nicht vorgewählt: das Bibliothekspaket ersetzt alle PDQ-Schritte, und ohne Versionsnummer sind z. B. „Java 8.0“ und „Java 10.0“ derselbe Name.
   - Bei Treffer wird das Paket über `CatalogService.ImportAsync` aus der Bibliothek angelegt bzw. ein vorhandenes Bibliothekspaket verwendet. Verschachtelte Verweise zeigen dann darauf.
   - Ohne Treffer wird normal importiert.
   - Der Vorschlag ist in der Vorschau änderbar (anderer Eintrag oder „trotzdem importieren“), weil Namensähnlichkeit kein sicherer Treffer ist.
7. **Tests in `tests/`:**
   - ein anonymisierter XML-Auszug und eine daraus gebaute Test-SQLite. Beide Leser müssen dasselbe Zwischenmodell liefern.
   - Abgedeckt werden: jeder Schritttyp, Registry- und File-Bedingungen, eine OS-Liste, ein verschachteltes Paket, ein deaktivierter Schritt und eine Namenskollision, Ersetzen mit Rückgängig und Bibliothekstreffer.

## Bewusst nicht im Umfang

- **Ziellisten (14):** Das sind gespeicherte Rechnerlisten für Deployments, sie entsprechen statischen Sammlungen. Sie haben nichts mit Paketen zu tun, und 14 Listen sind von Hand schnell angelegt.
- Zeitpläne, Deployment-Historie, Zugangsdaten und das „Auto Download Archive“.

## Beim Testen prüfen

Siehe [pdq-import-tests.md](pdq-import-tests.md).
