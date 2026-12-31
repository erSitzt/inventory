<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset="docs/logos/logo-dark.png">
    <source media="(prefers-color-scheme: dark)" srcset="docs/logos/logo.png">
    <img src="docs/logos/logo.png" alt="Inventory" height="80">
  </picture>
</p>

# Inventory

[English](README.md) · **Deutsch**

Inventarisierung und Softwareverteilung für Windows-Rechner in einer Anwendung – agentenlos über hinterlegte
Zugangsdaten. Die Oberfläche gibt es auf Deutsch und Englisch; Übersetzungen in weitere Sprachen sind willkommen
(siehe [Sprachen](#sprachen)).

![Übersicht](docs/screenshots/de/overview.png)

## Funktionen

Zu jeder Funktion gehört unten ein Bild der passenden Seite. Die Bilder stammen aus dem Simulationsmodus
(`Inventory:Simulate`), der ohne echte Rechner eine Beispielumgebung zeigt.

- [Übersicht und Verläufe](#übersicht-und-verläufe) · [Rechnerliste](#rechnerliste) · [Globale Suche](#globale-suche) ·
  [Inventar je Rechner](#inventar-je-rechner) · [Sicherheit und Konfiguration](#sicherheit-und-konfiguration) ·
  [Updates und Patch-Stand](#updates-und-patch-stand) · [Software und Apps](#software-und-apps) ·
  [Änderungsverlauf](#änderungsverlauf) · [Netzwerkgeräte](#netzwerkgeräte) · [Netzwerkkarte](#netzwerkkarte) · [IP-Adressen](#ip-adressen) · [Virtualisierung](#virtualisierung-und-vcenter)
- [Sammlungen und Wartungsfenster](#sammlungen-und-wartungsfenster) · [Pakete und Schritte](#pakete-und-schritte) ·
  [Erkennung, Voraussetzungen und Hinweis an den Benutzer](#erkennung-voraussetzungen-und-hinweis-an-den-benutzer) ·
  [Fertige Pakete](#fertige-pakete) · [Import aus PDQ Deploy](#import-aus-pdq-deploy)
- [Ein Paket bereitstellen](#ein-paket-bereitstellen) · [Pilotgruppe zuerst](#pilotgruppe-zuerst) ·
  [Zeitpläne und Pflicht-Verteilungen](#zeitpläne-und-pflicht-verteilungen) ·
  [Remote-Befehl und Fernzugriff](#remote-befehl-und-fernzugriff) · [Ereignisprotokolle](#ereignisprotokolle) · [Protokolldateien](#protokolldateien)
- [Gespeicherte Berichte](#gespeicherte-berichte) · [Alarme und Benachrichtigungskanäle](#alarme-und-benachrichtigungskanäle) ·
  [Lizenzzählung](#lizenzzählung) · [Microsoft-Lizenzierung](#microsoft-lizenzierung) · [Nachvollziehbarkeit](#nachvollziehbarkeit)

### Übersicht und Verläufe

Die Startseite (Bild ganz oben) zeigt, wie viele Rechner online und gescannt sind, was Aufmerksamkeit braucht
(Firewall aus, kein Echtzeit-Virenschutz, ausstehende Updates und Neustarts, Garantien, die innerhalb von 90 Tagen
enden …), die Betriebssysteme und die letzten Deployments. Für die Kennzahlen wird je Tag ein Wert festgehalten; so
zeigt die Übersicht auch 30-Tage-Verläufe, Verteilungen je Woche und das Alter der letzten Scans.

### Rechnerliste

![Rechnerliste](docs/screenshots/de/computers.png)

Rechner werden von Hand angelegt, aus dem Active Directory importiert oder melden sich über den [Agent](#agent) selbst
an. Die Liste zeigt Erreichbarkeit, letzten Scan und Sicherheitsampel und bietet Aktionen für die Auswahl: scannen, bereitstellen, Befehl ausführen, wecken, Agent
installieren. Die Erreichbarkeit lässt sich regelmäßig per Heartbeat prüfen (Rechner mit Namensauffälligkeiten
ausgenommen). Auf Wunsch scannt der Heartbeat danach jeden Rechner, der online ist und dessen letzter erfolgreicher Scan
älter als eine einstellbare Zahl von Stunden ist (Standard 24): wer beim geplanten Scan aus oder unterwegs war, wird
nachgeholt, sobald er wieder erreichbar ist.

Kommt ein Scan nicht durch, nennt die Liste die Ursache statt nur *fehlgeschlagen*: Der Rechner ist offline, der DNS
kennt den Namen nicht, die Adresse aus dem DNS hat jetzt ein anderer Rechner (welcher, wenn er es sagt), eine VPN-Adresse
ist nicht erreichbar oder neu vergeben, der Agent hat den Job nicht abgeholt, Zugriff verweigert oder blockiert. Die
ersten sind kein Fehler: Sie erscheinen grau, die Seite des Rechners erklärt sie, und der nächste Scan holt es nach. Nur
verweigerter oder blockierter Zugriff und unbekannte Fehler zählen in der Übersicht, im Filter und bei den
Benachrichtigungen als *Scan fehlgeschlagen*; der Filter *Scan nicht möglich* zeigt den Rest. Die Adressbereiche des VPN
stehen unter *Einstellungen → Scannen und Erreichbarkeit*; die Ursache ermittelt Inventory gleich nach dem gescheiterten Scan, indem es prüft, wer
unter der Adresse antwortet. Führt bei einem Scan ohne Agent ein anderer Rechner den Scan aus (veralteter DNS-Eintrag,
umbenannter Rechner), wird sein Inventar nicht beim eingetragenen Rechner gespeichert, außer die Prüfung des Zielnamens
ist abgeschaltet. Was der Agent liefert, stammt immer vom eigenen Rechner und wird gespeichert, auch unter einem anderen
Namen (dann wurde der Rechner umbenannt). Die Spalte *Letzter erfolgreicher Scan* zeigt, wann der Rechner zuletzt vollständig erfasst
wurde, und der Reiter *Scans* auf seiner Seite listet die letzten 100 Scans mit Ergebnis, Dauer und Meldung.

Filter lassen sich kombinieren: eine Sammlung, beliebig viele Bedingungen (online, Updates ausstehend, Firewall aus …),
die ein Rechner alle erfüllen muss, ein oder mehrere Gerätetypen und dazu ein Suchbegriff. Die Auswahl steht in der
Adresse (`computers?collection=3&filter=online,updates&type=laptop&q=pc-01`); eine Ansicht lässt sich so als Lesezeichen
speichern oder weitergeben. Das gilt in der ganzen Oberfläche: Reiter, Suche, Filter und der gewählte Eintrag stehen in
der Adresse (z. B. `computers/12?tab=software&q=office`, `updates?kb=KB5034441`, `audit?user=admin&from=2026-11-01`).
Aktualisieren behält die Ansicht, und *Zurück* führt zur vorigen Seite statt durch jeden Reiterwechsel oder Buchstaben.
Tabellen merken sich die gewählten Zeilen pro Seite im Browser. Chrome und Edge können die Oberfläche als App in einem
eigenen Fenster installieren (über HTTPS) (*Installieren* in der Adressleiste); sie braucht weiterhin den Server, offline geht nichts.
Jeden Dezember hängt eine Lichterkette an der Unterkante der Kopfleiste, die schaukelt, wenn die Maus sie berührt, und es schneit;
*Darstellung* in der Kopfleiste blendet das im Browser bis zum nächsten Dezember aus. Ist im Betriebssystem reduzierte Bewegung eingestellt,
leuchtet nur die Kette.

![Infokarte eines Rechners](docs/screenshots/de/computer-card.png)

Wo ein Rechnername steht – Bereitstellungsziele, Updates, Software, Änderungen, *Protokolle durchsuchen*, Lizenzen,
*Protokoll* –, steht ein kleines ⓘ daneben. Überfahren öffnet eine Karte mit IP-Adresse, DNS-Name, angemeldetem Benutzer
und Hauptbenutzer, Organisationseinheit, Betriebssystem und Modell; ein Klick hält sie offen, bis man daneben klickt.
Namen, IP- und MAC-Adressen haben einen Kopieren-Knopf, der beim Überfahren erscheint; Kopieren geht auch ohne HTTPS.
Listen zur Auswahl von Zielrechnern (Bereitstellen, Remote-Befehl, *Protokolle durchsuchen*) und die Ziele einer
Bereitstellung zeigen *IP · Benutzer · OU* in einer zweiten Zeile, damit nicht sprechende Namen erkennbar sind.
*Spalten* legt fest, was die Rechnerliste zeigt – neben den Standardspalten auch OU, Hauptbenutzer, DNS-Name,
Beschreibung, Standort, Zuständig und die eigenen Felder der Plugins; der Browser merkt sich die Wahl.

### Globale Suche

![Globale Suche](docs/screenshots/de/search.png)

Das Feld oben auf jeder Seite (*Strg K*) durchsucht alles auf einmal und listet die Treffer nach Art: Rechner, Geräte,
Subnetze, Software, offene Updates, Pakete, Bereitstellungen, Sammlungen, Berichte, Zeitpläne, Lizenzen,
Virtualisierungshosts und – für Administratoren – Protokollquellen. Pfeiltasten und Enter öffnen einen Treffer; Enter
ohne Auswahl öffnet die Ergebnisseite (`search?q=…`), auf der Chips die Treffer auf eine Art beschränken.

Rechner findet die Suche überall gleich – in der globalen Suche, der Rechnerliste, den Ziellisten für Bereitstellen,
Remote-Befehl und *Protokolle durchsuchen* und bei den Updates nach Rechnern: über Name, DNS-Name, IP-Adresse,
angemeldeten oder Hauptbenutzer, Organisationseinheit, Beschreibung, Betriebssystem, Modell, Seriennummer, Bestandsdaten
und die eigenen Felder der Plugins; die globale Suche prüft zusätzlich die Adressen weiterer Netzwerkkarten. Ein Treffer
außerhalb der sichtbaren Spalten sagt, warum er passt (z. B. *Seriennummer: 5CG1234XYZ*). Mehrere Wörter müssen alle passen (`laptop mueller`); `*` steht für
beliebige Zeichen, dann muss der ganze Wert passen (`10.0.1.*`, `*-lt-*`). Eine IP-Adresse findet auch ihr Subnetz.

### Inventar je Rechner

![Rechner im Detail](docs/screenshots/de/computer-detail.png)

Der Inventar-Scan liest System, Betriebssystem, Prozessor, Software, Hotfixes, Datenträger, Netzwerk, Dienste (mit
verzögertem und Trigger-Start und dem Exit-Code beendeter), lokale Benutzer und Administratoren. **Bestandsdaten** – Zuständig, Standort, Kostenstelle, Inventarnummer, Kaufdatum,
Garantieende, Tags und Notizen – werden auf der Seite gepflegt, über die API oder per Import einer CSV-Tabelle (der
Rechner-Export lässt sich bearbeiten und wieder einlesen). **Hauptbenutzer** ist, wer bei den Scans der letzten 30
Tage an den meisten Tagen eine interaktive Sitzung hatte (Konsole oder Remotedesktop); als Zugangsdaten hinterlegte
Konten, Dienste und geplante Aufgaben zählen nie. Der Reiter *Profile* listet die Benutzerprofile.

![Hardware](docs/screenshots/de/hardware.png)

**Hardware und Plattformsicherheit**: Gerätetyp (Desktop, Notebook, Server, virtuelle Maschine), UEFI und Secure Boot,
TPM, BitLocker je Laufwerk, Grafik, Speichermodule und freie Steckplätze, physische Datenträger mit Typ und Zustand,
Akkuzustand, Monitore und Drucker.

**Netzwerkdrucker der Benutzer**: mit welchen freigegebenen Druckern jeder Benutzer verbunden ist, welcher der
Standarddrucker ist und ob eine Gruppenrichtlinie sie zuweist – als *bereitgestellter Drucker* oder über die
Einstellungen (Preferences) –, mit dem Namen der Richtlinie. Weist die Richtlinie einen Drucker nicht mehr zu, die
Verbindung besteht aber noch, bleibt sichtbar, aus welcher sie früher kam; dafür braucht es einen Scan aus der Zeit der
Zuweisung. Bei Verbindungen ohne Richtlinie hält Windows nicht fest, ob der Benutzer, ein Anmeldeskript oder ein Programm
sie angelegt hat. Der Scan liest nur, was Windows auf dem Rechner selbst ablegt. Lesbar sind die Verbindungen nur, solange
der Benutzer angemeldet ist; die der anderen bleiben aus einem früheren Scan erhalten.

**Lizenzangaben** (Reiter *Lizenzierung*): Prozessorsockel und physische Kerne je Sockel, Windows-Edition und
Lizenzkanal (OEM, Retail, MAK, KMS), Serverrollen und -features, SQL-Server-Instanzen mit Edition und Version und bei
virtuellen Maschinen der Host, auf dem sie laufen. Ein Hyper-V-Host listet seine virtuellen Maschinen und bei
laufenden Gästen, was deren Integrationsdienste melden: Rechnername, Betriebssystem und IPv4-Adressen, mit Präfix, wo die
Netzwerkkonfiguration des Gasts einen kennt; eine ausgeschaltete VM behält ihre letzte Meldung. Jede VM wird über die
BIOS-UUID dem inventarisierten Gast zugeordnet (geklonte VMs mit derselben UUID über den VM-Namen oder den Rechnernamen,
den der Gast meldet), sonst über den Hyper-V-Host, den der Gast selbst über seine Integrationsdienste nennt, und der
Failover-Cluster wird festgehalten. Alles wird nur gelesen; was sich nicht lesen lässt, bleibt vom
vorigen Scan erhalten. Die Felder stehen auch in dynamischen Sammlungen und im Rechnerbericht zur Verfügung.

### Sicherheit und Konfiguration

![Sicherheit](docs/screenshots/de/security.png)

Firewall, Virenschutz und Windows-Update-Status, dazu die Systemkonfiguration: Remotedesktop und Authentifizierung auf
Netzwerkebene, Benutzerkontensteuerung, SMB 1, Credential Guard, Speicherintegrität, LSA-Schutz, vordefiniertes
Administratorkonto (aktiv, Kennwortalter), Windows-Aktivierung, letzte Anmeldung und Kennwortalter lokaler Konten.
Alles steht auch als Regel für Sammlungen bereit – „Rechner mit aktivem SMB 1“ ist eine Regel.

### Updates und Patch-Stand

![Updates](docs/screenshots/de/updates.png)

Ausstehende Updates je Rechner mit KB-Nummer, Klassifizierung und Schweregrad; Übersicht je Update (auf welchen
Rechnern es fehlt) und je Rechner (wer keine offenen Sicherheitsupdates hat), CSV-Export und Regeln für Sammlungen auf
installierte Hotfixes und ausstehende Updates. *Installieren …* startet eine Verteilung des Updates auf die Rechner,
denen es fehlt, mit dem Schritt **Windows Update**: Er sucht, lädt und installiert aus der auf dem Rechner
eingestellten Quelle (WSUS oder Microsoft Update) – alle Updates, nur Sicherheits- und kritische oder bestimmte
KB-Nummern. Funktioniert über SMB + Dienst oder Agent, nicht über WinRM. Für bestimmte Rechner verteilen *Installieren …*
auf der Rechnerseite (Abschnitt *Ausstehende Updates*) und *Ausstehende Updates installieren* in den Aktionen der
Rechnerliste alle ausstehenden Updates oder nur Sicherheits- und kritische, danach einen Neustart nur, wenn einer
aussteht (mit fünf Minuten Vorwarnung für den angemeldeten Benutzer) – oder ganz ohne Neustart: Dann werden die Updates
beim nächsten Neustart fertig. Inventory startet in diesem Fall nie neu; Neustartregeln, denen Windows Update selbst
folgt (Gruppenrichtlinie, Nutzungszeit), gelten weiterhin.

**Windows-Update-Richtlinie**: Der Scan liest die wirksame Richtlinie jedes Rechners – die Werte unter
`Policies\Microsoft\Windows\WindowsUpdate` (Gruppenrichtlinie) und die Update-Richtlinie aus Intune – und aus dem
Richtlinienergebnissatz (RSoP) des Rechners die GPO, aus der jeder Wert stammt, sowie GPOs mit niedrigerem Rang, die ihn
ebenfalls setzen. Der Reiter *Sicherheit* zeigt Quelle (WSUS-Server oder Microsoft Update), WSUS-Zielgruppe, automatische
Updates mit Zeitplan, jede Einstellung mit ihrer GPO, eine Warnung, wenn eine überstimmte GPO einen Wert anders setzt,
den Zeitpunkt der letzten Anwendung der Gruppenrichtlinie und die Domänengruppen – verschachtelte eingeschlossen –, mit
denen der Rechner sie angewendet hat. *Updates → Richtlinien* gruppiert alle Rechner nach Richtlinie (gleiche Werte aus
denselben GPOs) und zeigt so auf einen Blick, welche Server welchen Ring bekommen. Berichte haben Spalten für
Updatequelle, WSUS-Zielgruppe, automatische Updates, Update-GPOs, Konflikte und die Gruppen; Sammlungen filtern auf
*Windows-Update-GPO*, *WSUS-Zielgruppe* und *Gruppe für Gruppenrichtlinien*, und geänderte Werte erscheinen im Verlauf.
Die GPOs liest der Runner nur als Administrator oder Lokales System (Agent, SMB + Dienst).

### Software und Apps

![Software-Übersicht](docs/screenshots/de/software.png)

Die Software-Übersicht zählt jedes Programm über alle Rechner, nach Name und Version, und führt zu den Rechnern, die es
haben. *Deinstallieren …* entfernt ein Programm dort: still bei MSI-, Inno-Setup- und NSIS-Setups sowie bei Programmen
mit eingetragenem stillen Befehl, danach mit der Prüfung, dass es wirklich weg ist. Filter beschränken die Liste auf
Gerätetypen (Desktop, Notebook, Server …), eine Sammlung oder auf Programme, die für alle Benutzer bzw. pro Benutzer
installiert sind; die Anzahlen, die gezeigten Rechner, *Deinstallieren …* und der CSV-Export richten sich danach.

![Apps](docs/screenshots/de/apps.png)

**Apps (MSIX/AppX, Store)**: Der Scan erfasst die App-Pakete des Rechners samt der Angabe, ob sie für neue Benutzer
bereitgestellt sind; Sammlungen können danach filtern, und ein Schritt *App entfernen* entfernt eine App für alle
Benutzer und auf Wunsch auch für künftige. Bestandteile von Windows und Laufzeitbibliotheken bleiben unberührt, und ein
zu weit gefasster Name entfernt nichts.

**Windows-Features und WSL**: Der Scan erfasst, welche optionalen Windows-Features eingeschaltet sind, benannt wie bei
DISM (z. B. `NetFx3`, `Microsoft-Hyper-V-All`), im Reiter *Windows-Features* des Rechners. Ist das Windows-Subsystem für
Linux eingerichtet, zeigt der Reiter *WSL* dessen Version und die Distributionen der Benutzer mit WSL-Version, Größe und
letzter Nutzung – das ist die letzte Änderung der virtuellen Festplatte der Distribution, also nur bei WSL 2.
Distributionen gehören einem Benutzer und sind nur lesbar, solange er angemeldet ist; die der übrigen Benutzer bleiben
aus einem früheren Scan erhalten. Sammlungen können nach *Windows-Feature*, *WSL eingerichtet*, *WSL: Tage seit der
letzten Nutzung* und *WSL-Distribution* filtern, etwa nach allen Rechnern, auf denen WSL in den letzten 30 Tagen lief.

### Änderungsverlauf

![Änderungen](docs/screenshots/de/changes.png)

Jeder Scan wird mit dem vorigen verglichen: installierte, entfernte und aktualisierte Software, Hotfixes, Dienste,
lokale Administratoren, Windows-Features, WSL-Distributionen, Netzwerkdrucker, die Windows-Update-Richtlinie, Hardware und Systemkonfiguration erscheinen als Änderungen mit Zeitpunkt – je Rechner im Reiter
*Verlauf* und für alle Rechner unter *Änderungen*. Ein Hotfix, der aus der Liste fällt, erscheint als *ersetzt*: Windows
führt vom kumulativen Update nur den aktuellen Stand, das des Vormonats verschwindet mit dem neuen.

### Netzwerkgeräte

![Netzwerkgeräte](docs/screenshots/de/devices.png)

Drucker, Switches, Router, Firewalls, Access Points, Speicher, Linux-Server, Hypervisoren, Kameras, IP-Telefone und
USVs: Der Server durchsucht die eingetragenen Adressbereiche (CIDR, von–bis oder einzelne Adressen, höchstens 4096 je
Bereich) und stellt fest, was antwortet – ohne Anmeldung an den Geräten und ohne Agent:

- **Ping und gängige Ports** (30 TCP-Ports wie SSH, HTTP/HTTPS, SMB, RDP, IPP, JetDirect 9100, RTSP, SIP).
- **SNMP** mit den SNMPv3-Benutzern und Communities, die unter *SNMP-Zugang* hinterlegt sind (verschlüsselt
  gespeichert; ohne Eintrag `public`): Name, Beschreibung, Standort, Kontakt, Laufzeit, Modell, Seriennummer und
  Firmware (ENTITY-MIB), Erkennung von Routern und Switches (IP-Forwarding, Bridge-MIB) und die ARP-Tabelle von
  Routern, aus der die MAC-Adressen von Geräten in anderen Subnetzen kommen. Drucker melden **Verbrauchsmaterial und
  Seitenzähler** (Drucker-MIB), USVs ihr Modell (USV-MIB), Sophos-Firewalls Modell, Firmware, Seriennummer und die
  Laufzeit des Geräts statt der des SNMP-Agenten (SFOS-FIREWALL-MIB).
- **Modell, Artikelnummer, Seriennummer und Firmware** kommen je aus der ersten Quelle, die einen Wert liefert: einer
  MIB des Geräts selbst (Drucker, USV, NAS, Sophos-Firewall), dem Gehäuse-Eintrag der ENTITY-MIB, der Tabelle bekannter sysObjectIDs in
  [`models`](models) für Geräte ohne ENTITY-MIB (etwa HP 1810 und 1820) und Mustern für die sysDescr von Comware-,
  ProCurve/ArubaOS-Switch- und HP-Web-Smart-Switches. Die Geräteseite zeigt neben jedem Wert die Quelle; ein Wert aus
  einer besseren Quelle bleibt, wenn diese einmal nicht antwortet. Alle vier lassen sich unter **Bearbeiten** von Hand
  setzen (etwa die Seriennummer vom Typenschild); der Scan überschreibt sie dann nicht mehr, außer unter der Adresse
  meldet sich ein anderes Gerät (andere sysObjectID); die Geräteseite markiert einen abweichenden Scan-Wert und setzt
  das Feld auf ihn zurück. Administratoren tragen eigene sysObjectIDs unter
  **Einstellungen › Gerätemodelle** ein oder mit **In die sysObjectID-Tabelle übernehmen** auf der Seite eines Geräts;
  sie gehen der mitgelieferten Tabelle vor.
- **SNMPv3** (USM) wird zuerst versucht, danach die Communities mit v2c und v1. Authentifizierung: MD5, SHA-1,
  SHA-256, SHA-384, SHA-512; Verschlüsselung: DES, AES-128, AES-192, AES-256. Für AES-192/256 gibt es zwei Arten, den
  Schlüssel zu verlängern: nach dem Blumenthal-Entwurf (Net-SNMP `AES-256`) und nach dem Reeder-Entwurf, den Cisco und
  andere verwenden (*AES-256 (Cisco)*, Net-SNMP `AES256C`); sie unterscheiden sich nur bei MD5 und SHA-1. Passwörter
  brauchen mindestens 8 Zeichen. SNMPv3-Benutzer gelten für alle Bereiche; ein Bereich kann eigene Communities haben.
  Ein Benutzer mit falschem Passwort oder unbekanntem Namen kostet wenige Millisekunden (das Gerät meldet es), ein
  falsches Passwort für die Verschlüsselung oder die falsche AES-Variante einen Timeout je Gerät, weil das Gerät
  verwirft, was es nicht entschlüsseln kann. Das **Zeitlimit** je SNMP-Anfrage (jede wird zweimal versucht) liegt
  standardmäßig bei 1,2 s und lässt sich unter *SNMP-Zugang* zwischen 0,5 und 10 s einstellen, außerdem je Bereich im
  Bereichsdialog: Große Stacks oder ein ausgelasteter Core-Switch brauchen eventuell mehr, dafür dauert dann auch jede
  Adresse des Bereichs länger, die nicht auf SNMP antwortet.
- **LLDP-Nachbarn und MAC-Tabellen** von Switches (LLDP-MIB, Q-BRIDGE- oder BRIDGE-MIB, Portnamen aus der IF-MIB): Die
  Detailseite eines Switches listet seine Ports mit dem Nachbarn, den jeder meldet, und den Rechnern und Geräten, die
  dort gelernt sind; Ports, die zu einem weiteren Switch oder Router führen, zeigen nur, wie viele Adressen
  durchlaufen. Als solcher Uplink gilt ein Port, an dem LLDP einen Switch oder Router meldet oder an dem die
  MAC-Adresse eines anderen bekannten Switches gelernt ist. Jedes Gerät und jeder Netzwerkadapter auf der Rechnerseite
  zeigt den **Switch-Port**, an dem er hängt (aus LLDP, sonst aus den MAC-Tabellen; mit dem Telefon oder Access Point
  dazwischen, falls vorhanden), und das MCP-Werkzeug `get_computer` liefert ihn ebenfalls. Ein Rechner-Scan meldet nur
  Adapter mit IP-Adresse; das Dock oder der USB-Adapter eines Notebooks, das zuletzt zu Hause gescannt wurde, fehlte
  deshalb: Inventory merkt sich die Adapter früherer Scans 180 Tage, zeigt sie auf der Rechnerseite unter *In früheren
  Scans gesehen* mit ihrem Switch-Port und rechnet sie dem Rechner an den Switch-Ports zu, solange kein anderer Rechner
  den Adapter jetzt hat (ein geteiltes Dock zählt für den, der es zuletzt hatte). Ein Gerät, das per LLDP den Namen
  eines Rechners oder die MAC-Adresse eines seiner Adapter meldet (lldpd unter Linux, manche Netzwerkkarten und Docks),
  ist dieser Rechner, und die Adresse, die es meldet, gehört ihm. Der Scan liest auch die
  **Portliste** jedes Switches (Ethernet-Ports und Portbündel aus der IF-MIB mit Link-Status, Geschwindigkeit und der am
  Switch eingetragenen Beschreibung), damit auch freie Ports zu sehen sind. Aus der MAU-MIB kommt das genutzte Medium
  dazu (Kupfer, Glasfaser oder Direct-Attach-Kabel) mit dem Ethernet-Typ wie `1000BASE-SX`; bei einem
  Dual-Personality-Port ist das die gerade aktive Hälfte. Bei großen Switches kostet das je Scan einige SNMP-Anfragen
  mehr (ab v2c mit GETBULK). Bei Switches mit Portbündeln liest er, welche Ports zu welchem Bündel gehören und ob sie
  darin Verkehr tragen (IEEE8023-LAG-MIB mit dem LACP-Zustand, sonst der Interface-Stapel der IF-MIB), und ob das Bündel
  LACP nutzt (aus dem LACP-Zustand, bei Comware aus der HH3C-LAG-MIB). Adressen, die der Switch an einem Bündel lernt,
  ziehen nur durch, wenn seine Mitglieder zu einem weiteren Switch führen, denn LLDP läuft über die Mitglieder.
- **Stacks**: Bei HPE/Aruba-Stacking (HP-Stack-MIB, z. B. 2920 und 2930M) und Comware-IRF (HH3C-Stack-MIB) zeigt die
  Detailseite die Mitglieder mit Rolle, Modell, Seriennummer, Firmware und Priorität und die Stacking-Kabel mit ihrem
  Link, bei IRF mit den Ports, die zu jedem IRF-Port gebunden sind (z. B. `FortyGigE1/0/52`). Sie sagt auch, ob ein
  Kabel ausfallen darf (Ring) oder ob der Ausfall eines einzelnen Kabels den Stack teilen würde (Kette). Die Mitglieder
  eines IRF dürfen verschiedene Modelle sein. Das MCP-Werkzeug `get_switch_ports` liefert den Stack mit. Aruba VSF und
  CX VSX werden noch nicht gelesen.
- **Hardware**: Netzteile, Lüfter und Module eines Switches (ENTITY-MIB) mit Modell, Seriennummer, dem Stack-Mitglied,
  in dem sie stecken, und ihrem Zustand, auch leere Schächte. Der Zustand kommt aus den Alarmen der ENTITY-STATE-MIB,
  bei Comware aus dessen eigenem Fehlerstatus; Switches, die keins von beiden melden, zeigen ihn als unbekannt. Ein
  Lüfter, der bei kühlem Switch steht, gilt als in Ordnung: HPE meldet ihn als „disabled“ ohne Alarm.
  `get_switch_ports` liefert die Teile mit.
- **Banner und Weboberfläche**: das SSH-Banner (verrät Ubuntu, Debian, RouterOS …), Titel und Server-Kopfzeile der
  Webseite, der Realm ihrer Anmeldung und das Subjekt ihres TLS-Zertifikats.
- **MAC-Hersteller** aus dem öffentlichen IEEE-Register, für Geräte im eigenen Subnetz des Servers oder hinter einem
  Router, der auf SNMP antwortet.
- **Windows-Rechner** nennen ihren Namen über SMB und werden mit der Rechnerliste verknüpft; fehlen sie dort, sind sie
  als *Nicht inventarisiert* markiert und lassen sich mit *In Rechnerliste übernehmen* übernehmen – einzeln auf der
  Detailseite oder mehrere auf einmal in der Liste (auswählen, oder nach *Nicht inventarisiert* filtern, um alle zu
  übernehmen). Der neue Rechner heißt so, wie er sich über SMB nennt (sonst nach DNS-Name oder Adresse), und ist sofort
  mit dem Gerät verknüpft; gibt es schon einen Rechner dieses Namens, wird das Gerät nur verknüpft. Linux-Server werden
  ebenfalls erkannt, die Rechnerliste inventarisiert aber nur Windows.

![Gerätedetails](docs/screenshots/de/device-detail.png)

Die Detailseite zeigt, was jeder Hinweis ergeben hat, und verlinkt die Weboberfläche des Geräts. Eine falsch erkannte
Art lässt sich von Hand korrigieren; Name und Notizen bleiben beim nächsten Scan erhalten. Ein Zeitplan mit der Aktion
*Gerätescan im Netzwerk* hält die Liste aktuell, die Alarmregel *Ein neues Gerät taucht im Netz auf* meldet
Neuzugänge, und die Liste gibt es als CSV und über die API (`/api/devices`).

![Adressbereiche](docs/screenshots/de/device-ranges.png)

Der Scan spricht jede Adresse eines Bereichs auf 30 Ports an; ein Intrusion-Detection-System kann das als Portscan
melden – also vorher dem Netzwerkteam Bescheid geben. Geroutete Subnetze müssen vom Server aus erreichbar sein (ICMP, die
genannten Ports, UDP 161 für SNMP).

#### Fotos

Netzwerkgeräte und Rechner tragen Fotos: das Typenschild, Aufkleber mit Inventarnummer und IP-Adresse, den ganzen
Schrank. *Fotos hinzufügen* nimmt mehrere Dateien auf einmal (JPEG, PNG, WebP und HEIC); auf Telefon und Tablet öffnet
*Foto aufnehmen* die Kamera. HEIC-Fotos von iPhone und iPad werden dabei in JPEG umgewandelt, auch wenn sie von einem
Windows-PC kommen, dessen Browser sie nicht öffnen kann. Ein Foto kann mehrere Geräte zeigen: Foto öffnen, die anderen unter *Auch zu sehen* auswählen, und
es erscheint bei jedem davon. Ein Rechner und sein Eintrag in der Geräteliste teilen sich ihre Fotos. Hinzufügen und
Bearbeiten verlangt die Berechtigung *Fotos hinzufügen und bearbeiten* (ab Werk Operatoren); wer das Inventar sieht,
sieht auch die Fotos.

Der Browser verkleinert ein Foto auf höchstens 3200 Pixel; Standort, Kamera und andere Metadaten werden vor dem Speichern
entfernt. Eine falsche Zuordnung lösen Sie im Foto unter *Zu sehen*. Das Foto bleibt dabei erhalten; gehört es zu keinem
Gerät mehr, steht es wieder im Foto-Eingang. Dorthin wandern auch die Fotos eines gelöschten Geräts. Das Foto selbst löscht
nur *Löschen*.
Netzwerkgeräte haben außerdem ein Feld für die eigene Inventarnummer (*Bearbeiten*), das auch die Suche findet.

Ein KI-Modell kann die Beschriftung auf den Fotos lesen, siehe [Fotos auslesen (KI)](#fotos-auslesen-ki).

#### Foto-Eingang

**Nach einem Rundgang** durch Server- und Netzwerkräume fügen Sie alle Fotos auf einmal unter *Foto-Eingang* hinzu (bis
zu 100 je Vorgang) und ordnen sie danach zu: Foto öffnen und Gerät wählen. Liest die KI die Fotos aus, schlägt der Eingang
das Gerät nach Seriennummer, Inventarnummer, MAC-Adresse, IP-Adresse oder Name vor; *Alle Vorschläge annehmen* ordnet sie
in einem Schritt zu. Ein Merkmal, das auf mehrere Geräte passt, führt zu keinem Vorschlag. Unbrauchbare Fotos nimmt
*Löschen* gleich im Eingang weg; *Zuordnung aufheben* holt ein eben zugeordnetes Foto zurück.

### Netzwerkkarte

![Netzwerkkarte](docs/screenshots/de/network-map.png)

![Netzwerkkarte, ein Subnetz aufgeklappt](docs/screenshots/de/network-map-expanded.png)

Subnetze, Router, Netzwerkgeräte und Rechner als interaktives Diagramm, abgeleitet aus dem, was ohnehin bekannt ist:
Adresse und Maske der Netzwerkadapter jedes Rechners, die Schnittstellen, die Router per SNMP melden (`ipAddrTable`),
die CIDR-Bereiche des Gerätescans und die Standard-Gateways der Rechner. Der Gerätescan aller Bereiche prüft auch diese
Gateways; stellen sie sich als dasselbe Gerät heraus (gemeinsame Schnittstellen, MAC-Adresse, Seriennummer, SNMP-Name
oder SNMP-Engine-ID), werden sie ein Knoten – typischerweise die zentrale Firewall in der Mitte, die Subnetze darum. Zwei
Geräte mit verschiedenen Seriennummern (oder, wo eine fehlt, verschiedenen SNMP-Engine-IDs) werden nie von selbst eins, auch
nicht mit gleichem SNMP-Namen oder einer Adresse, die beide melden, etwa den Standard-VPN-Adressen jeder Sophos-Firewall; das
geht nur von Hand. Switches,
Router, Access Points und Telefone, die sich per LLDP gegenseitig melden, verbindet eine gestrichelte Linie; beim
Darüberfahren stehen die Ports beider Enden daran. Außerdem verfolgt der
Scan den Weg vom Server zu je einem Ziel in jedem Subnetz (ICMP mit steigender TTL, wie `tracert`): aufeinanderfolgende
Hops verbinden Router untereinander, der letzte Router vor einem Subnetz gilt als dessen Gateway (so finden
Gateway-Adressen auch ohne SNMP zu ihrem Router), und ein Knoten für den Inventory-Server zeigt, wo er im Netz steht. Die Karte
beginnt mit dieser Übersicht, jedes Subnetz als Karte mit seinen Gerätearten und deren Anzahl. Ein Klick öffnet ein
Subnetz: zuerst die Netzinfrastruktur, dann Server und Speicher, dann Peripherie, zuletzt die Rechner als Gruppe, die
sich mit einem weiteren Klick öffnet. Die Suche öffnet die Subnetze ihrer Treffer, Subnetz-Filter und Gerätearten
grenzen die Ansicht ein, beim Überfahren werden die Verbindungen hervorgehoben, Subnetze und Router lassen sich
verschieben (die Anordnung merkt sich der Browser), und das Diagramm lässt sich als PNG speichern. Subnetze ohne bekannte Maske werden als /24 angenommen und gestrichelt gezeichnet.
Unter „Relevante Netze“ legen Administratoren fest, welche Netze zum Unternehmen gehören (CIDR beliebiger Größe
oder `192.168.10.x`, etwa das Firmennetz und die VPN-Pools). Die Karte zeichnet dann nur diese; die Heimnetze der Notebooks
zählen gesammelt unter „Heim- und Fremdnetze“, und Traceroute und Gateway-Prüfung bleiben innerhalb dieser Netze. Ein Gateway mehrerer Subnetze heißt einfach „Gateway“; Operatoren können ihm per Klick einen Namen geben.
Gateways, die zu einem Gerät gehören, aber keines der genannten Merkmale zeigen (etwa die VLAN-Schnittstellen einer
Firewall, die kein SNMP beantwortet und je VLAN eine andere MAC-Adresse nutzt), lassen sich unter „Gateways
zusammenführen“ vereinen (in jeder Ansicht der Karte und auf der Seite des Geräts); das gilt, bis sie dort wieder
getrennt werden, und beides steht im Audit-Protokoll. Router und Firewalls, deren Weboberfläche dasselbe TLS-Zertifikat
zeigt, schlägt Inventory dort nur vor (der Knopf zeigt, wie viele): Ein Wildcard- oder Werkszertifikat kann auf mehreren
Geräten liegen, deshalb werden sie erst mit „Zusammenführen“ ein Gerät, und „Nicht dasselbe Gerät“ blendet den Vorschlag
aus, bis ein weiteres Gerät mit diesem Zertifikat dazukommt. Der Scan liest auch das Zertifikat des WatchGuard-
Verwaltungsports 4117 und des Sophos-Admin-Ports 4444 und versucht TLS auf einem HTTP-Port, der unverschlüsseltes HTTP
abweist (etwa 8080 einer WatchGuard Firebox). Eine WatchGuard erkennt Inventory an ihrer sysObjectID oder, ohne SNMP, am
offenen Port 4117, auch unter ihren virtuellen (VRRP-)Adressen. Switches auf Basis von Broadcom FASTPATH
(UniFi-Switches, EdgeSwitch, manche Netgear-Modelle) melden die sysObjectID von Broadcom; ihr Hersteller kommt stattdessen
aus sysDescr oder der MAC-Adresse, Broadcom nur, wenn beide keinen nennen. Adressen, die so ein Switch an seiner CPU-Schnittstelle oder an einem Bridge-Port ohne Schnittstelle (65) lernt, bleiben aus der MAC-Tabelle: Sie gehören zum Switch, nicht zu einem Port. Ein Gerät, das unter mehreren Adressen gescannt wurde, ist überall
ein Gerät, nicht nur in den Subnetzen: Verkabelung, Switch-Ports und Pfad zeigen einen Knoten mit allen seinen Adressen
(die Pfadsuche findet ihn unter jeder davon), und die Geräteseite nennt die anderen Adressen mit den Belegen.
Das Diagramm nutzt [Cytoscape.js](https://js.cytoscape.org/) (MIT-Lizenz), das mit dem Server ausgeliefert wird.

Die Karte hat fünf Ansichten. **Verkabelung** (Standard, sobald der Gerätescan LLDP-Nachbarn oder MAC-Tabellen kennt)
zeigt, wie Switches, Router und Firewalls verbunden sind – durchgezogene Linien aus LLDP mit den Ports beider Seiten –
und was laut MAC-Tabellen an ihren Ports hängt: Geräte (ab drei gleicher Art an einem Switch als ein Knoten, etwa alle
Telefone), die Rechner je Switch als eine Gruppe und Hypervisor-Hosts mit der Zahl ihrer VMs. Eine virtuelle Maschine zählt zu ihrem Host (Hyper-V, vCenter oder XCP-ng); eine, deren Host
niemand meldet, erscheint als „Host unbekannt“, und steht ihre Adresse an einem Port, an dem nur ein Host hängt,
markiert eine gepunktete Linie diesen Host als den vermutlichen. Ein Klick auf einen Knoten zeigt seine Verbindungen mit
Ports, die Rechner oder VMs mit Switch-Port und VLAN und seine Befunde; VLAN-Filter und Schalter für die Geräte an Ports
und die Portnummern dünnen das Bild aus. **Subnetze** ist die oben beschriebene Karte. **Übersicht** stellt Kennzahlen
(Switches, belegte Ports, VMs mit und ohne bekannten Host, Befunde) neben eine dunkle Fassung der Verkabelung und eine
Liste der Befunde: LLDP-Nachbarn, die nicht im Inventar sind (Access Points darunter als ein Befund mit ihren Namen und
Subnetzen; ein ESXi-Host, der über seinen Distributed Switch LLDP sendet, zählt als dieser Host, mit seinem Namen statt
als Gerät), Switches, die außerhalb ihrer IRF-Ports mit sich selbst verbunden sind (ein Kabel zwischen zwei eigenen
Ports), VMs ohne bekannten Host, Ports mit fünf oder mehr
Adressen ohne LLDP-Nachbarn (vermutlich ein Switch ohne Verwaltung), Geräte, die noch SNMP v1/v2c beantworten, obwohl
SNMPv3-Benutzer eingerichtet sind, Switches ohne MAC-Tabelle, Geräte, die früher auf SNMP geantwortet haben, es aber
nicht mehr tun, obwohl sie erreichbar sind (ihr SNMP-Zugang für den Server hat sich geändert, ihre Ports fehlen deshalb
oder sind veraltet), und Switches, die der letzte Scan ihres Bereichs nicht gefunden hat. Ein Klick auf einen Befund
hebt seine Knoten hervor.
**Switch-Ports** zeigt die Front jedes Switches: jeden Port als Kachel, gefärbt nach dem, was daran hängt (Uplink,
Hypervisor-Host, Rechner, Telefon, Gerät, Access Point, VMs ohne bekannten Host, viele Adressen ohne LLDP-Nachbarn,
etwas außerhalb des Inventars, frei). Gibt es für das Modell ein **Port-Layout**, sind Vorder- und Rückseite danach
gezeichnet, je Stack-Mitglied untereinander (jedes nach seinem eigenen Modell, auch ein gemischter IRF):
RJ45-Buchsen, SFP-Käfige und breitere QSFP-Käfige in ihren echten Gruppen, Dual-Personality-Ports als Buchse und Käfig
nebeneinander mit gedimmter ungenutzter Hälfte (aus der MAU-MIB), Modulschächte mit den Ports ihres Moduls oder als
leer markiert, dazu Netzteile, Lüfter und Stacking-Modul mit ihrem Zustand (ein Modul, dessen Zustand der Switch nicht
meldet, wie die 2930M für alle außer ihrem Master, gilt als funktionierend, wenn einer seiner Ports Link hat) und der
Verwaltungsport, wo das Modell seine Buchse hat. Ein aufgeteilter QSFP-Käfig (Breakout) zeigt seine Lanes als schmale
Streifen, jeder gefärbt und wählbar wie ein Port, und zählt als seine Lanes; die Lanes eines Käfigs, der nicht
aufgeteilt ist (Aruba CX meldet 1/1/49:1 bis :4 trotzdem), bleiben verborgen und zählen nicht. Die Angaben zum gewählten
Port bleiben beim Herunterblättern eines langen Stacks im Blick. Ports, die der Switch nicht meldet, sind schraffiert;
weitere Ports, die kein Layout verortet, stehen darunter. Portbündel (Trk, Bridge-Aggregation, lag) bekommen
stattdessen eine Tabelle: LACP oder statisch, die Mitglieder mit ihrem Zustand (im Bündel, nicht ausgewählt, kein
Link), die Gegenstelle aus dem LLDP der Mitglieder und wie viele Links Verkehr tragen; Bündel ohne gemeldete Mitglieder
stehen zusammengefasst darunter; Bündel ohne Mitglieder, Link und etwas dahinter bleiben weg (Switches mit Broadcom
FASTPATH wie UniFi führen jedes mögliche als 3/1 bis 3/26). In der Zeichnung sind die Mitglieder violett umrandet, ein
Klick auf ein Bündel hebt sie hervor. Verwaltungsports (oobm, M-GigabitEthernet, mgmt) haben einen eigenen Abschnitt.
Ein Switch ohne Ports (keine SNMP-Antwort, beim letzten Scan nicht gefunden, meldet keine Ports) steht am Ende mit dem
Grund, und über der Zeichnung eines Switches, dessen Ports aus einem früheren Scan stammen, steht ein Hinweis darauf.
Weder Bündel noch Verwaltungsports zählen zu den freien oder belegten Ports. Die Layouts sind
JSON-Dateien in [`layouts/switches`](layouts/switches), je Modell eine, erkannt an Produktnummer oder Modellname (oder an einer Wortfolge
wie `5710 24SFP+`, wenn der Switch keine Produktnummer meldet und kein Wort allein eindeutig ist), und die Quelle sagt, ob ein Layout an Fotos, über SNMP oder nur nach Datenblatt geprüft ist. Unter *Switch-Layouts*
(Schaltfläche in der Ansicht, Berechtigung devices.edit) lässt sich ein Layout in Inventory anpassen oder anlegen: Der
Editor enthält die Modelle, die Port-Blöcke von Vorder- und Rückseite und einen JSON-Reiter und zeigt den Entwurf als
Vorschau an einem echten Switch. Für einen Switch ohne Layout beginnt er mit einem Entwurf aus den Ports, die der
Switch meldet. Eigene Layouts liegen in der Datenbank und gelten vor den mitgelieferten; jedes Modell darf nur in einem
eigenen stehen. Als JSON heruntergeladen kommt eines per Pull Request nach `layouts/switches`. Ohne Layout sind die Kacheln nach den Portnamen gruppiert (etwa ein Block je Stack-Mitglied) und geschätzt angeordnet:
zwei Reihen mit den ungeraden Ports oben, in Zwölfergruppen, die Uplink-Ports am Ende (24+4, 48+4) abgesetzt. Ein
Stack zeigt seine Mitglieder untereinander in der Reihenfolge ihres Rings, sodass Nachbarn übereinander liegen, mit den
Stacking-Kabeln von Port zu Port: vorne bei IRF über QSFP+-Ports, hinten zwischen den Stacking-Modulen; ein Kabel ohne
Link ist rot gestrichelt. Ein Stack mit offenem oder geteiltem Ring steht als Befund in der Liste. Die Ansicht zeigt
den Standort des Switches (seine sysLocation, geschrieben als „Gebäude / Raum / Schrank“). Weil ein Stack nur eine
sysLocation hat, pflegen Operatoren den Standort je Mitglied in Inventory, auf Wunsch mit Höheneinheit: Mitglieder an
einem Standort stehen dann von oben nach unten nach HE. Für einen einzelnen Switch baut das Formular den Befehl, der
die sysLocation auf dem Switch setzt (ProCurve, Comware, Aruba CX, Cisco). Kürzel für Gebäude und Standorte legen
Administratoren unter Einstellungen → Standorte der Switches fest; das Formular warnt vor Schreibvarianten eines
bekannten Standorts und vor Wörtern wie „links“, die von der Blickrichtung abhängen. Ein Klick auf einen Port zeigt LLDP-Nachbarn, Link-Status, Geschwindigkeit, Beschreibung, VLANs und jede
dort gelernte Adresse mit ihrem Besitzer; auffällige Ports stehen unter der Front. **Pfad** beantwortet „Wo hängt
das?“ für einen Rechner, ein Gerät, einen Host, eine VM oder eine MAC-Adresse: den Switch-Port mit VLAN, das Telefon
oder den Access Point dazwischen oder den Host einer VM, den Weg von dort über die Switches bis zum Gateway (Firewall
oder Router) und die Belege für jeden Schritt (welcher Switch welche Adresse gelernt hat, welche LLDP-Meldung, welcher
Hypervisor). Ein vermuteter Host ist als solcher markiert; ohne Port nennt die Seite mögliche Gründe (offline, von
keinem Switch gelernt, Switches ohne Verwaltung, Switches außerhalb des Gerätescans). Das MCP-Werkzeug
`get_network_topology` liefert dieselbe Verkabelung als Text, auf Wunsch nur für einen Knoten und seine Verbindungen;
`get_switch_ports` liefert die Ports eines Switches, `find_network_path` den Pfad eines Rechners, Geräts oder einer
Adresse mit seinen Belegen.

### IP-Adressen

![IP-Adressen](docs/screenshots/de/ip-addresses.png)

![Ein Subnetz mit seiner Adresskarte](docs/screenshots/de/ip-subnet.png)

Belegte und freie Adressen je Subnetz, für den Moment, in dem ein neuer Server eine IP braucht. Administratoren legen
die Subnetze an (/20 bis /30), mit Name, VLAN, Gateway und ausgenommenen Bereichen wie dem DHCP-Pool. Jedes Netz lässt
sich als CIDR eintragen; dazu schlägt der Dialog die Netze vor, die das Inventar schon kennt – aus den Netzwerkkarten der
Rechner, der Netzwerkkarte, den Bereichen des Gerätescans und den virtuellen Maschinen eines angebundenen vCenters und
der Hyper-V-Hosts. So tauchen auch die VLANs von Servern außerhalb der Domäne auf, sofern die VMware Tools oder die
Hyper-V-Integrationsdienste ihre Adressen melden. XCP-ng und
Xen Orchestra melden die Adressen der Gäste ohne Präfix: Sie gelten als belegt, schlagen aber keine Netze vor. Jedes Subnetz wird regelmäßig geprüft (standardmäßig alle 12 Stunden, oder mit *Jetzt
scannen*): Ping, die ARP-Tabelle des Servers und die A- und PTR-Einträge der DNS-Zonen im Active Directory, per LDAP
gelesen mit Domänencontroller und Zugangsdaten des [AD-Abgleichs](#active-directory) – nur lesend. Ist das Verzeichnis
nicht lesbar, liefert der Resolver des Servers die Reverse-Namen. Dazu kommt alles, was das Inventar weiß: alle
Adressen der Netzwerkkarten der Rechner, die Netzwerkgeräte, die Schnittstellen der Router und die Adressen, die
virtuelle Maschinen in vCenter, XCP-ng und auf Hyper-V-Hosts über ihre Gastwerkzeuge melden – auch für Server, die nicht
inventarisiert sind.

Jede Adresse bekommt einen Zustand, die Hinweise dahinter stehen daneben:

| Zustand | Bedeutung |
|---|---|
| Belegt | hat in den letzten 30 Tagen auf Ping geantwortet oder stand in der ARP-Tabelle, ist das Gateway, ein in 30 Tagen gesehener Rechner bzw. ein Gerät hat sie, oder eine VM hat sie in 30 Tagen gemeldet |
| Nur DNS | es gibt einen A-Eintrag (oder einen PTR, dessen Name wieder hierher zeigt), geantwortet hat aber niemand – ausgeschaltet, oder Ping ist gesperrt wie unter Windows üblich |
| Veraltet | nur alte Spuren: ein PTR, dessen Name nicht mehr auf diese Adresse auflöst (der typische Rest in Reverse-Zonen), ein dynamischer DNS-Eintrag, der seit 30 Tagen nicht aufgefrischt wurde, eine letzte Antwort oder Sichtung im Inventar vor mehr als 30 Tagen |
| Frei | gar nichts |
| Ausgenommener Bereich / Reserviert | liegt in einem ausgenommenen Bereich oder ist reserviert |

Die Seite eines Subnetzes zeigt die Adressen als farbige Karte (rot belegt, orange nur DNS, gelb veraltet, blau
reserviert, grau ausgenommen, grün frei; ein Klick sucht die Adresse in der Liste darunter) und als Liste mit
Filtern nach Zustand. *Freie IPs suchen* wählt eine oder mehrere freie Adressen – auf Wunsch als zusammenhängenden
Block, von unten oder von oben, und auf Wunsch auch veraltete – und pingt jeden Kandidaten direkt vor der Anzeige noch
einmal an; wer antwortet, wird übersprungen und als belegt vermerkt. Das Ergebnis lässt sich kopieren oder mit einer
Notiz (z. B. „neuer SQL-Server, Ticket 4711“) und optionalem Enddatum reservieren; reservierte Adressen werden nie
angeboten und nach dem Datum von selbst freigegeben. Operatoren prüfen und reservieren, Administratoren verwalten die
Subnetze.

Skripte bekommen dasselbe über die API: `GET /api/subnets/<id>/free?count=3&contiguous=true` liefert freie Adressen,
`POST /api/subnets/<id>/reservations` mit `{"count": 1, "note": "web01"}` sucht und reserviert sie in einem Schritt.

### Virtualisierung und vCenter

Die Seite *Virtualisierung* listet die physischen Hosts mit ihren virtuellen Maschinen, nach Cluster sortiert:
Hyper-V-Hosts aus dem Inventar-Scan (mit Gast-Betriebssystem und IPv4-Adressen aus den Integrationsdiensten) und
ESXi-Hosts aus einem VMware-**vCenter**. Unter *Einstellungen → Virtualisierung* lassen sich beliebig viele Systeme einrichten – mehrere vCenter, Pool-Master oder
Xen-Orchestra-Instanzen, jedes mit einem kurzen Namen wie vcenter1 –, und die Seite gruppiert die Hosts nach Plattform,
System und Cluster. Für ein vCenter trägt man dessen Adresse und ein Konto mit Leserechten ein; der Server liest Hosts (Sockel, physische Kerne,
Modell, Cluster) und virtuelle Maschinen (BIOS-UUID, vCPUs, Betriebszustand, Gastname, IPv4-Adressen aus den VMware Tools) über die vSphere-Schnittstelle
nach Zeitplan oder auf Knopfdruck und ändert dort nichts. Ein selbst signiertes Zertifikat wird nur über seinen
SHA-256-Fingerabdruck angenommen, den ein fehlgeschlagener Lauf anzeigt. Jede virtuelle Maschine wird über die BIOS-UUID
ihrem inventarisierten Rechner zugeordnet, sonst über den Namen; inventarisierte VMs, die kein Host führt, stehen
gesondert, weil die Lizenzberechnung sie keinem Host zuordnen kann.

**XCP-ng** (und Citrix Hypervisor) funktioniert genauso: unter *Einstellungen* die Adresse des Pool-Masters und ein
Konto eintragen – die Rolle read-only genügt; der Server liest Hosts (Sockel, physische Kerne, soweit die XAPI sie
meldet, Modell), den Pool und die virtuellen Maschinen (UUID, vCPUs, Host, Betriebszustand, Gastname, Betriebssystem
und IPv4-Adressen vom Gastagenten) über die XAPI (JSON-RPC), nur lesend. Ein Xen-Gast meldet die UUID der VM als BIOS-UUID; die Zuordnung
klappt also wie bei VMware.

Mit **Xen Orchestra** lassen sich dieselben Pools stattdessen über dessen REST-Schnittstelle lesen, mit einem
Authentication Token statt eines Kennworts (das Token als Kennwort einer Zugangsdaten-Eintragung speichern; der
Benutzername wird nicht verwendet). Für dieselben Pools entweder die direkte XCP-ng-Verbindung oder Xen Orchestra
einrichten, nicht beides.

### Sammlungen und Wartungsfenster

![Sammlungen](docs/screenshots/de/collections.png)

Sammlungen sind statisch (von Hand gewählt) oder dynamisch über Regeln wie „Chrome installiert mit Version unter 141“.
Regeln gibt es für Software, Apps, Hardware, Sicherheitszustand, Updates, Active Directory, Bestandsdaten, Dienste,
Netzwerk und Scan-Alter; `*` dient bei „ist gleich“ als Platzhalter, und „Mitglied der Sammlung“ kombiniert Sammlungen
(bis zu drei Ebenen tief).

Zur Ordnung lässt sich eine Sammlung unter eine **übergeordnete Sammlung** hängen (z. B. nach Standort oder Abteilung,
oder veraltete unter einem Knoten); die Liste zeigt sie als eingerückten, zuklappbaren Baum, der Browser merkt sich, was zugeklappt ist. Die übergeordnete Sammlung ordnet nur den Baum: Sie enthält nicht die Rechner ihrer Kinder, und Regeln werden nicht
vererbt. Wird eine Sammlung gelöscht, rücken ihre Kinder eine Ebene nach oben.

![Sammlung bearbeiten](docs/screenshots/de/collection-edit.png)

Eine Sammlung kann ein **Wartungsfenster** tragen (Wochentage und Uhrzeit); dazu gibt es ein Standardfenster.
Deployments und Zeitpläne mit der Option „Nur im Wartungsfenster“ halten Rechner zurück, deren Fenster geschlossen ist,
und starten sie, sobald es beginnt. Ein Rechner in mehreren Sammlungen darf laufen, sobald eines seiner Fenster offen
ist.

### Pakete und Schritte

![Paket](docs/screenshots/de/package.png)

Ein Paket ist eine Folge von Schritten, jeder mit Bedingungen und Fehlerverhalten:

- **Installation** einer MSI oder EXE aus den Paketdateien, **Befehl**, **PowerShell**, **Dateien kopieren**,
  **Dienst** (starten/stoppen/neu starten), **Warten**, **Neustart**, **Scan**, **eingebettetes Paket**
- **Registrierung**: einen Wert setzen oder löschen oder einen Schlüssel löschen, ohne Skript – typisiert
  (Zeichenfolge, DWORD, QWORD, mehrteilige Zeichenfolge, binär), in der 64- oder 32-Bit-Ansicht und bei `HKCU` in den
  Einstellungen des angemeldeten Benutzers
- **Windows-Feature**: optionale Features ein- oder ausschalten (DISM); ein ausstehender Neustart wird gemeldet
- **Kopieren von einer Freigabe**: sehr große Dateien kommen von einer Freigabe oder einem Pfad auf dem Rechner, statt
  über den Server zu laufen (das Computerkonto braucht Leserechte auf die Freigabe)
- **Deinstallation**, **App entfernen** und **Windows Update** (siehe oben)

Schritte nach einem Neustart laufen automatisch weiter, sobald der Rechner wieder da ist. Jeder Schritt läuft als
Lokales System, in der Sitzung des angemeldeten Benutzers oder als Konto gewählter Zugangsdaten
([Ausführungskontext](#ausführungskontext)) und kann mit
Pause wiederholen (automatisch, wenn gerade eine andere Installation läuft), vorher den freien Speicherplatz prüfen und
benannte Programme schließen – auf Wunsch nach einem Hinweis an den Benutzer.

![Registrierungs-Schritt](docs/screenshots/de/step-registry.png)

Ein Paket ist „in Arbeit“, bis ein Administrator es **freigibt**; Operatoren und Zeitpläne verteilen nur freigegebene
Pakete, und jede Änderung an Schritten, Erkennung oder Dateien hebt die Freigabe auf.

### Erkennung, Voraussetzungen und Hinweis an den Benutzer

![Erkennung, Voraussetzungen und Hinweis an den Benutzer](docs/screenshots/de/package-sections.png)

- **Erkennung**: woran zu erkennen ist, dass das Paket schon installiert ist (Programmname mit Mindestversion,
  MSI-Produktcode, Datei oder Registry-Schlüssel). Solche Rechner werden übersprungen und als „bereits installiert“
  gemeldet; auf Wunsch läuft dieselbe Prüfung nach dem letzten Schritt noch einmal, sodass ein Setup, das Erfolg meldet,
  ohne zu installieren, als fehlgeschlagen gilt.
- **Voraussetzungen**: die Pakete, die dieses braucht („benötigt die .NET-Runtime“). Sie laufen vor seinen Schritten,
  jedes nur dort, wo seine eigene Erkennung es nicht schon findet, und müssen danach erkennbar sein, wenn das Paket die
  Überprüfung verlangt.
- **Hinweis an den Benutzer mit Aufschub**: Der angemeldete Benutzer wird vor dem Start gefragt und darf eine
  einstellbare Zahl von Malen verschieben (Vorgabe: dreimal um 60 Minuten); danach erscheint nur noch ein Hinweis und
  die Installation beginnt. Ohne Antwort startet sie nach fünf Minuten, ohne angemeldeten Benutzer sofort. Funktioniert
  über SMB + Dienst und Agent, nicht über WinRM.

### Fertige Pakete

![Paketbibliothek](docs/screenshots/de/library.png)

Die [Paketbibliothek](#paketbibliothek) bietet Pakete gängiger Programme, täglich aus den winget-Manifesten erzeugt:
Import per Klick, automatische Übernahme neuer Versionen und eine mitwandernde dynamische Sammlung „… veraltet“ – so
hält ein Zeitplan „Chrome auf *Chrome veraltet*“ jeden Rechner aktuell.

### Import aus PDQ Deploy

![PDQ-Import: Vorschau mit Installationsprüfung](docs/screenshots/de/pdq-import.png)

Vorhandene Pakete aus PDQ Deploy werden samt Schritten, Bedingungen und Ordnern übernommen, statt sie von Hand
nachzubauen. Quelle ist die neueste Sicherung direkt vom PDQ-Server, ein XML-Export oder eine Kopie der Datenbank. Die
Vorschau zeigt, welche Pakete auf den Rechnern noch installiert sind, und schlägt passende Pakete aus der
Paketbibliothek vor. Einzelheiten unter [PDQ-Deploy-Import](#pdq-deploy-import).

### Ein Paket bereitstellen

![Bereitstellen](docs/screenshots/de/deploy-dialog.png)

Ein Deployment zielt auf Rechner oder eine Sammlung und läuft parallel. Optionen:

- danach **neu scannen**, **Offline-Rechner nachholen**, sobald sie antworten (bis zu drei Tage). Ein Rechner, dessen
  Agent den Job abholt, gilt als erreichbar, solange sich der Agent meldet – offene Ports braucht er nicht, etwa im
  Homeoffice über das VPN
- **Wake-on-LAN**: ausgeschaltete Rechner wecken und nachholen, sobald sie antworten; *Wecken* auf der Rechnerseite tut
  dasselbe von Hand ([Details](#wake-on-lan))
- **Nur im Wartungsfenster**
- **Grenzen**: nach einer Anzahl oder Quote von Fehlern keine weiteren Rechner mehr starten und begrenzen, wie viele
  Rechner gleichzeitig laufen – ein kaputtes Paket erreicht nicht alle Rechner
- **Pilotgruppe** (siehe nächster Abschnitt)

![Deployment](docs/screenshots/de/deployment.png)

Die Liste zeigt, wer jedes Deployment gestartet hat: ein Benutzer, ein API-Token oder ein Zeitplan.
Die Deployment-Seite zeigt den Stand je Rechner live, mit der Ausgabe jedes Schritts; sie lässt sich abbrechen, und
fehlgeschlagene Rechner lassen sich wiederholen. Rechner, die warten – offline, außerhalb ihres Wartungsfensters, im
Neustart oder vom Benutzer verschoben –, zeigen, warum. Der Abbruch beendet den laufenden Schritt auf dem Rechner, mit
und ohne Agent. Ein Rechner, der auf den Abbruch nicht mehr reagiert (etwa weil er mitten im Job neu gestartet ist), wird
nach spätestens einer halben Minute trotzdem beendet und als abgebrochen geführt; so blockiert ein hängendes Deployment nie
ein Update des Servers. Agentlose Jobs über SMB geben außerdem von selbst auf, wenn nach den
Zeitlimits der Schritte plus zehn Minuten kein Ergebnis da ist.

### Pilotgruppe zuerst

![Gestufter Rollout](docs/screenshots/de/deployment-pilot.png)

Ein Deployment oder Zeitplan kann eine Pilotgruppe nennen. Ihre Rechner laufen zuerst; die übrigen folgen nach einer
Wartezeit – oder gar nicht, wenn zu viele der Pilotgruppe fehlgeschlagen sind. *Übrige Rechner jetzt starten*
überspringt die Wartezeit. Details unter [Gestufter Rollout](#gestufter-rollout).

### Zeitpläne und Pflicht-Verteilungen

![Zeitpläne](docs/screenshots/de/schedules.png)

Zeitpläne scannen, verteilen ein Paket auf eine Sammlung oder verschicken einen Bericht: täglich, wöchentlich,
monatlich (ein Tag des Monats oder z. B. „drei Tage nach dem zweiten Dienstag“), in festen Abständen oder einmalig,
auf Wunsch mit Enddatum. Ein Lauf, der wegen eines ausgeschalteten Servers ausfiel, wird binnen eines Tages nachgeholt
oder ausgelassen. **Pflicht-Verteilungen** halten eine Sammlung versorgt: Jedes Mitglied bekommt das Paket einmal,
später hinzukommende Rechner folgen von selbst, und der Zeitplan zeigt, wie viele Mitglieder es schon haben.

![Zeitplan bearbeiten](docs/screenshots/de/schedule-edit.png)

### Remote-Befehl und Fernzugriff

![Remote-Befehl](docs/screenshots/de/run.png)

Ein Befehl (cmd oder PowerShell) läuft auf mehreren Rechnern zugleich, als Lokales System, als Konto der Zugangsdaten
oder als angemeldeter Benutzer, mit Live-Ausgabe je Rechner. Die Rechner werden in einer durchsuchbaren Liste angehakt
oder aus einer Sammlung übernommen; eine Auswahl in der Rechnerliste kommt mit. Er erreicht die Rechner mit den dort
eingetragenen Zugangsdaten oder mit beliebigen hinterlegten, die für diesen Lauf gewählt werden ([als Konto der
Zugangsdaten](#konto-für-den-agentenlosen-zugriff)). Je Rechner bietet das Menü *Fernzugriff* Remoteunterstützung, das
Spiegeln einer Sitzung, Remotedesktop und TeamViewer/AnyDesk ([Details](#fernzugriff)).

### Ereignisprotokolle

![Ereignisprotokolle eines Rechners](docs/screenshots/de/computer-events.png)

Auf der Rechnerseite lesen Operatoren die Windows-Ereignisprotokolle auf Anforderung (Reiter *Ereignisse*): System und
Anwendung als Vorgabe, dazu Setup, das Sicherheitsprotokoll (nur Administratoren) oder jeder Kanal wie
`Microsoft-Windows-PowerShell/Operational`, gefiltert nach Ebene, Zeitraum, Quelle, Ereignis-ID und Text. Der Runner liest
sie auf dem Rechner, wie jeder Job über SMB, WinRM oder den Agenten; eine zusätzliche Firewall-Freigabe braucht es nicht,
und gespeichert wird nichts. Das Ergebnis lässt sich ohne neue Abfrage filtern und durchsuchen: Ebenen als Chips mit
ihren Zählern, eine Suche über Quelle, ID und Text, sortierbare Spalten, und ein Klick auf eine Zeile zeigt die ganze
Meldung.

![Ereignisprotokolle eines Deployments](docs/screenshots/de/deployment-events.png)

Bei einem Deployment liest der Reiter *Ereignisse* die Zielrechner für den Zeitraum ihrer Installation, 5 bis 60 Minuten
davor bis ebenso lange danach, jeweils nach der Uhr des Rechners. Eine Zeitleiste zählt die Ereignisse ab dem Start der
Installation; die Zielrechner darüber zeigen ihre Fehler und Warnungen und filtern per Klick, ein gewählter Rechner zeigt
seine Schritte auf der Zeitleiste. Jeder Zielrechner verweist außerdem auf seine eigenen Ereignisse während der
Installation. Die API (`POST /api/computers/<id>/events`) und das MCP-Werkzeug `query_event_log` (auch mit einem
Deployment) stellen dieselbe Abfrage, etwa für die Frage „Welche Fehler hat Deployment 39 in den Ereignisprotokollen
hinterlassen?“.

### Protokolldateien

![Protokolldateien eines Rechners](docs/screenshots/de/computer-logs.png)

Software von Drittanbietern schreibt oft eigene Logdateien. *Protokollquellen* sagen, welche: ein Name, Pfade mit
Umgebungsvariablen, `*` in jedem Teil, `{User}` für jedes Benutzerprofil und `{IisLogDirs}` für die Logordner der
IIS-Sites, und für welche Rechner sie gelten (alle, mit einer Software, mit einem Dienst, eine Sammlung oder bestimmte
Rechner). Standardquellen bringt Inventory mit; sie gelten von selbst, sobald der Scan den passenden Dienst findet: IIS
(auch umgestellte Logordner aus `applicationHost.config`), SQL Server, DHCP-Server, NPS (Accounting-Protokolldateien, Ablehnungen als Fehler), Intune Management Extension,
ConfigMgr-Client, Microsoft Defender und der Inventory-Agent, dazu auf jedem Rechner die Protokolle von Windows Installer,
Windows-Wartung (CBS, DISM) und SetupAPI. Administratoren legen unter *Protokollquellen* eigene an, testen sie auf einem
Rechner und schalten Standardquellen ab.

Auf der Rechnerseite listet der Reiter *Protokolldateien* die Dateien aller Quellen, die dort gelten, mit Größe, Alter und
den Fehlerzeilen in ihrem Ende; ein Klick zeigt Ende, Anfang oder die ganze Datei, gefiltert nach Text oder `/Regex/`, nur
Fehler oder mit Warnungen, mit Kontextzeilen und auf Wunsch mitlaufend. Der Runner liest auf dem Rechner, über SMB, WinRM
oder den Agenten, auch Dateien, in die ein Programm gerade schreibt, erkennt UTF-16 (MSI-Protokolle) und liest nur Dateien,
die zu den Pfaden der Quelle passen; gespeichert wird nichts, jedes Lesen steht im Protokoll. Betrachter und Operatoren
lesen nur Dateien aus Quellen; Administratoren können auch einen freien Pfad öffnen.

![Protokolle durchsuchen](docs/screenshots/de/log-search.png)

*Protokolle durchsuchen* sucht in einer Quelle auf bis zu 50 Rechnern zugleich – den Mitgliedern einer Sammlung, den
Zielrechnern eines Deployments (nur Dateien, die seit ihrer Installation geändert wurden) oder ausgewählten – und fasst
gleiche Zeilen über die Rechner zusammen, mit Zahlen, Pfaden und Text in Anführungszeichen ausgeblendet. Die API
(`/api/log-sources`, `/api/computers/<id>/logs`, `/api/logs/search`) und die MCP-Werkzeuge `list_logs`, `read_log` und
`search_logs` können dasselbe, etwa für die Frage „Warum meldet die App seit dem Update Fehler? Schau in ihre Logs.“
KI-Assistenten lesen nur Dateien aus Quellen, auch mit Administrator-Token.

### Gespeicherte Berichte

![Bericht](docs/screenshots/de/report.png)

Gespeicherte Listen von Rechnern, Software, ausstehenden Updates, Verteilungen oder Änderungen – auf eine Sammlung
beschränkt, mit gewählten Spalten und Sortierung; im Browser, als CSV, Excel oder PDF, oder per Zeitplan als E-Mail.
Elf fertige Beispiele (Hardware, Sicherheitsstatus, Patch-Stand, Bestandsliste …) dienen unverändert oder als Vorlage
([Details](#berichte)).

### Alarme und Benachrichtigungskanäle

![Benachrichtigungen](docs/screenshots/de/notifications.png)

Kanäle für E-Mail (SMTP mit STARTTLS/TLS, auf Wunsch Anmeldung mit gespeicherten Zugangsdaten) und Webhooks (Microsoft
Teams, Slack oder schlichtes JSON), jeweils mit Testknopf. E-Mails kommen gestaltet – Kopfleiste in der Farbe der
Dringlichkeit, betroffene Rechner als Tabelle mit Links, Knöpfe – oder als reiner Text für Ticketsysteme; Teams bekommt
eine Karte mit demselben Inhalt. **Alarmregeln** schicken eine Nachricht, wenn ein Rechner in eine Sammlung kommt, eine
Sammlung oder die Scan-Fehler eine Anzahl erreichen, eine Verteilung mit Fehlern endet, ein Rechner oder Netzwerkgerät
hinzukommt, eine Lizenz überschritten ist, eine Verteilung auf Freigabe wartet, das HTTPS-Zertifikat abläuft oder ein
Zeitplan, der Verzeichnisabgleich, die Sicherung, die Server-Aktualisierung oder ein Plugin-Auftrag fehlschlägt – mit
Pause je Regel und Wahl der Kanäle. **Prüfungen** sehen sich jeden Rechner an – Laufwerk fast voll, Datenträger meldet
Fehler, Virenschutz oder Firewall aus, Systemlaufwerk unverschlüsselt, Updates oder Neustart seit Tagen ausstehend,
länger nicht gesehen oder nicht gescannt, Akku verschlissen, Garantie läuft ab, automatischer Dienst läuft nicht – und ins Netzwerk – Gerät nicht mehr
gefunden, Verbrauchsmaterial eines Druckers knapp, Subnetz fast voll, Host der Virtualisierung nicht verbunden –,
melden jedes Problem einmal, erinnern auf Wunsch daran und melden, wenn es behoben ist, sofort oder einmal am Tag in
einer Sammelmail; der Reiter *Offene Probleme* zeigt, was sie gerade finden ([Details](#benachrichtigungen)).

### Lizenzzählung

![Lizenzen](docs/screenshots/de/licenses.png)

Je Produkt eintragen, wie viele Lizenzen vorhanden sind; das Inventar zählt die Rechner, auf denen die Software
installiert ist, und zeigt, was fehlt oder frei ist, mit Kosten und Ablaufdatum. Eine Alarmregel meldet überschrittene
Lizenzen.

### Microsoft-Lizenzierung

Die Seite *Microsoft-Lizenzierung* schätzt, welche Microsoft-Lizenzen das Inventar braucht, und stellt sie dem
erfassten Bestand gegenüber – eine Schätzung nach versionierten Regeln (`rules/microsoft/*.json`), keine Aussage für
ein Audit.

- **Windows Server** wird je physischem Host berechnet – Hyper-V-Hosts aus dem Scan, ESXi-Hosts aus dem vCenter (siehe
  [Virtualisierung](#virtualisierung-und-vcenter)) und physische Windows-Server: physische Kerne mit den Mindestmengen
  (8 je Prozessor, 16 je Server, 2-Kern-Pakete), dann *Standard* (alle Kerne erneut je zwei Windows-Server-VMs),
  *Datacenter* (beliebig viele VMs) und mit aktiver Software Assurance oder Abonnement *je VM* (mindestens 8 Kerne je
  VM). Eine laufende VM zählt als Windows-Server-VM, solange nicht bekannt ist, dass ein anderes Betriebssystem darauf
  läuft – aus ihrem eigenen Inventar, sonst aus den VMware Tools, dem Xen-Gastagenten oder den
  Hyper-V-Integrationsdiensten. Gewählt wird die günstigste zulässige Variante, mit Ihren Preisen je Paket oder dem
  Listenpreis der Regeldatei; die übrigen bleiben je Host sichtbar.
- **Cluster**: Kernlizenzen dürfen nur alle 90 Tage auf einen anderen Host umziehen, VMs jederzeit. Wandern die VMs
  eines Clusters (Live-Migration, vMotion, DRS, HA), wird jeder Host für alle VMs des Clusters lizenziert oder – mit
  SA – jede VM einzeln, deren Lizenz mit ihr wandert; der ganze Cluster wird auf eine Art lizenziert, denn gemischt wäre
  eine umgezogene VM nicht gedeckt. Ist die Live-Migration abgeschaltet oder nicht lizenziert und werden VMs nur selten
  von Hand umgezogen, zählt jeder Host nur seine eigenen VMs. Eingeschaltetes vSphere DRS oder HA (aus dem vCenter, dem
  XCP-ng-Pool bzw. Xen Orchestra gelesen) heißt, die VMs wandern; sonst gilt die Voreinstellung, und jeder Cluster lässt
  sich im Reiter Windows Server einstellen. SQL Server folgt demselben Gedanken: mit SA wandern die Lizenzen mit den VMs
  (License Mobility), ohne SA braucht jeder Host sie für alle SQL-VMs des Clusters. Die Seite verlinkt die
  Lizenzleitfäden und Product Terms von Microsoft, auf denen die Regeln beruhen.
- Der **Bestand** wird von Hand erfasst oder als CSV importiert (`Product;Quantity;Version;SA until;Contract;Notes`);
  Produkte sind die Schlüssel aus der Regeldatei. Bedarf, Bestand und Differenz je Produkt stehen auf einen Blick; CSV,
  PDF und `GET /api/licensing` exportieren sie.
- **Die Version zählt**: Eine Lizenz deckt ihre Version und ältere (Downgrade-Recht), nie eine neuere. Jeder Host braucht
  die höchste Windows-Server-Version, die auf ihm läuft – Host und VMs, im Cluster mit wandernden VMs alle VMs des
  Clusters; SQL Server ebenso die höchste Version seiner Instanzen. Mit Software Assurance deckt eine Lizenz zusätzlich
  jede Version, die bis zum Ende der SA erscheint, und behält dieses Recht danach. Bedarf, Bestand und Fehlendes stehen
  je Version da (etwa genug Kerne für 2022, aber nicht für 2025). Bestand ohne Version deckt jede Version, mit Hinweis;
  eine unbekannte Version auf einem Server zählt als die neueste und steht bei den Lücken.
- **Datenlücken** – virtuelle Maschinen ohne bekannten Host, Hosts ohne Prozessorangaben, abgelaufene Software
  Assurance – werden aufgelistet statt geschätzt.
- **SQL Server** wird aus den gescannten Instanzen berechnet, mit der höchsten Edition je Server bzw. VM: physische
  Server je Kern (alle Kerne, mindestens 4 je Prozessor); VMs je VM (vCPUs, mindestens 4 – ab SQL Server 2022 nur mit SA
  oder Abonnement) oder über die Lizenzierung des ganzen Hosts in der Edition der VMs (so viele VMs wie Kernlizenzen, mit
  Enterprise und SA beliebig viele). Developer, Express und Evaluation kosten nichts; eingesetzte Developer- und
  Evaluation-Instanzen werden aufgelistet, weil sie nicht produktiv laufen dürfen. Standard Server + CAL erscheint als
  Hinweis.
- Jeder Host und jeder SQL-Server zeigt den **Rechenweg** Schritt für Schritt mit den eingesetzten Zahlen, die Varianten
  mit ihren Kosten und ab wie vielen VMs sich Datacenter (Windows Server) bzw. der ganze Host (SQL Server) bei Ihren
  Preisen lohnt. Der Reiter *So wird gerechnet* erklärt die Regeln und zeigt die Schwellen und einen Beispielhost.
- CALs und Windows-Clients folgen; ihr Bestand lässt sich schon erfassen.

### Nachvollziehbarkeit

![Protokoll](docs/screenshots/de/audit.png)

Anmeldungen, Befehle, Deployments und jede Änderung mit Benutzer, Rolle und Herkunft (Weboberfläche, API, API-Token);
Filter, CSV-Export und Aufbewahrungsfrist ([Details](#protokoll)). Außerdem dabei: CSV-Export der Rechnerliste,
tägliche Datensicherung und eine REST-API mit interaktiver Dokumentation ([API](#api)).

## So funktioniert der Zugriff

Auf dem Zielrechner führt immer derselbe kleine **Runner** (`InventoryRunner.exe`, .NET Framework 4.8) einen Job aus.
Rechner ohne .NET Framework 4.8 (Windows Server 2012 bis 2016, frühe Windows-10-Stände) bekommen stattdessen denselben
Runner als eine eigenständige .NET-10-Datei (rund 40 MB, einmal je Runner-Version kopiert); das wählt der Server selbst.
Windows 7 und Server 2008 R2 führen nur den kleinen Runner aus: **Rechner → .NET Framework 4.8 installieren** installiert es
dort mit dem Offline-Installer von Microsoft – ohne Runner, über ADMIN$ und den Dienststeuer-Manager. Den Installer lädt
der Server einmal (Signatur geprüft) in den Ordner `netfx` seines Datenverzeichnisses; ohne Internetzugang
`ndp48-x86-x64-allos-enu.exe` selbst dorthin kopieren. Meist ist ein Neustart nötig, den Inventory nicht auslöst.
Wie er dorthin kommt, bestimmt der Transport – einstellbar global und je Rechner:

| Transport | Voraussetzung auf dem Ziel | Job läuft als |
|---|---|---|
| SMB + Dienst (Standard) | Freigabe `ADMIN$`, Port 445, Konto mit lokalen Adminrechten | Lokales System |
| WinRM | PowerShell-Remoting aktiv, Port 5985, PowerShell im vollen Sprachmodus | hinterlegtes Konto |
| Agent (optional) | Dienst „Inventory Agent“, ausgehende Verbindung zum Server | Lokales System |

Auf dem Zielrechner entsteht `%SystemRoot%\Inventory` (nur SYSTEM und Administratoren): der Runner bleibt dort unter
`Runner\<Versions-Hash>` liegen, Job-Verzeichnisse unter `Jobs` werden nach jedem Lauf entfernt. Der SMB-Transport
richtet einmalig den Dienst `InventoryRunner` ein (Start manuell) und startet ihn für jeden Job mit der Job-ID; der
Dienst endet, sobald der Job fertig ist. Je Rechner läuft ein Job zur Zeit – ein zweiter wartet auf den ersten.

**Lässt sich ein Job nicht zustellen** (Port zu, Freigabe oder Dienst nicht erreichbar), versucht der Server mit
*Einstellungen → Scannen und Erreichbarkeit → Bei Zustellfehlern den anderen Transport versuchen* WinRM statt SMB und
umgekehrt. Auf einem Windows-Rechner mit Agent geht ein Job, den der Agent nicht binnen 2 Minuten abgeholt hat (Rechner
aus, Agent läuft nicht), dann über den Standard-Transport, sofern agentenloser Zugriff für alle Jobs erlaubt ist – mit
denselben Namensprüfungen wie jeder agentenlose Job; das Deployment-Protokoll sagt es. Nie, solange der Agent mit einem
anderen Job beschäftigt ist oder den Job schon übernommen hat, und nie auf Macs. Der Rechner behält den Transport
„Agent“; scheitern alle Wege, nennt der Fehler jeden Versuch.

Um alles von einem Rechner zu entfernen: `sc delete InventoryRunner` und `%SystemRoot%\Inventory` löschen.

**Rechner, die der DNS nicht kennt.** Der Server spricht einen Rechner über seinen Namen an (bzw. den vollen DNS-Namen,
den er kennt). Kennt der DNS der Domäne den Namen nicht – ein DMZ-Server, ein Rechner in einer Arbeitsgruppe, ein
veralteter oder fehlender Eintrag –, gibt es zwei Wege:

- *Verbindungsadresse* (Rechnerseite → *Bearbeiten*): eine IP-Adresse oder ein DNS-Name, über die der Server den
  Rechner statt über seinen Namen anspricht – für Erreichbarkeit, Scan, Verteilung, Befehle und Fernzugriff. Sie gilt
  so, wie sie eingetragen ist.
- Ohne sie nimmt der Server die **zuletzt bekannte IP-Adresse** des Rechners, wenn der DNS den Namen als unbekannt
  meldet – dort, wo der Rechner selbst zuletzt gesehen wurde (siehe unten). Sie gilt nur, solange sich dort der
  Rechner mit seinem eigenen Namen meldet: Bevor die Erreichbarkeitsprüfung ihn zählt und bevor ein Job dorthin geht,
  fragt der Server den Rechner unter der Adresse nach seinem Namen, ohne sich anzumelden. Antwortet ein anderer oder
  keiner, wird der Job nicht zugestellt; Zugangsdaten gehen also nicht an den Rechner, dem der DHCP die Adresse
  inzwischen gegeben hat. Der Job auf dem Rechner prüft den Namen noch einmal. Welcher Weg gilt, zeigt die
  Rechnerseite unter *Verbindung*.

Über eine IP-Adresse meldet sich Windows mit NTLM statt Kerberos an: SMB + Dienst funktioniert, solange NTLM erlaubt
ist; WinRM über eine IP braucht *TrustedHosts* oder HTTPS auf dem Server und wird daher nicht eingerichtet – dafür SMB
oder den Agenten nehmen.

**IP-Adressen aus dem DHCP.** Die meisten Rechner bekommen ihre Adresse vom DHCP, und Laptops wechseln zwischen Büro,
VPN und Heimnetz. Die *IP-Adresse* eines Rechners ist deshalb nicht das, was der DNS gerade sagt, sondern wo der
Rechner selbst zuletzt gesehen wurde:

- die Erreichbarkeitsprüfung hat ihn dort gefunden – er hat mit seinem eigenen Namen geantwortet;
- sein Agent kam von dort (im Homeoffice meist eine Adresse aus dem VPN-Bereich);
- ein Mac hat sie in seinem Scan gemeldet, oder der Gerätescan hat den Rechner dort mit Namen gefunden.

Eine Adresse, die sieben Tage nicht bestätigt wurde, erscheint grau: Der DHCP kann sie inzwischen einem anderen Rechner
gegeben haben. Das ⓘ neben der Adresse auf der Rechnerseite zeigt die letzten zehn Adressen, mit wann zuerst und
zuletzt gesehen und wodurch. Der Gerätescan ordnet ein Windows-Gerät, das seinen Namen nicht nennt, einem Rechner nur
über eine Adresse zu, die am letzten Tag bestätigt wurde. In der IP-Verwaltung zählt eine Adapter-Adresse aus dem DHCP
bis 30 Tage nach dem Scan, der sie gemeldet hat, als belegt, eine feste so lange, wie der Rechner gesehen wird. Kommen innerhalb
weniger Minuten mehrere Agenten von derselben Adresse – ein Reverse Proxy oder NAT vor dem Server –, zählt diese
Adresse für keinen von ihnen.

### Konto für den agentenlosen Zugriff

Scans, Deployments und die Agent-Installation über SMB oder WinRM verbinden sich mit einem hinterlegten Konto
(*Zugangsdaten*; eines ist der Standard, ein Rechner kann ein eigenes haben). Der Agent braucht kein solches Konto.
Alles Folgende gilt für die Rechner, die der Server agentenlos erreicht, nicht für den Server selbst.

Ein eigenes Konto für einen Rechner wird auf seiner Seite mit *Bearbeiten* eingetragen; für mehrere Rechner auf einmal
hakt man sie in der Rechnerliste an und wählt *Aktionen → Zugangsdaten setzen* (leer = wieder der Standard). Die
Übersicht eines Rechners zeigt, welches Konto gilt und ob es am Rechner eingetragen oder der Standard ist.

**Was das Konto auf jedem Zielrechner braucht**

| Voraussetzung | Warum |
|---|---|
| Mitglied der lokalen Gruppe *Administratoren* (empfohlen) | Schreiben nach `ADMIN$` (`%SystemRoot%\Inventory`) und Anlegen, Ändern und Starten des Dienstes `InventoryRunner` über den Dienststeuerungs-Manager; über WinRM Anlegen desselben Ordners und Starten des Runners. Eine engere Delegation über Zugriffslisten (Dienststeuerungs-Manager, Freigabe, Ordner, WinRM-Sitzungskonfiguration) ist denkbar, aber nicht getestet und muss alle diese Rechte abdecken – unterstützt ist die Einrichtung über die lokalen Administratoren. |
| Netzwerkanmeldung erlaubt | „Auf diesen Computer vom Netzwerk aus zugreifen“ muss es einschließen (Standard: *Administratoren*), „Zugriff vom Netzwerk auf diesen Computer verweigern“ darf es nicht – Vorsicht bei Sicherheits-Baselines, die *Lokales Konto und Mitglied der Gruppe „Administratoren“* sperren. |
| Volles Administrator-Token über das Netzwerk | Domänenkonten bekommen es von Haus aus. **Lokalen** Konten filtert Windows die Adminrechte bei Netzwerkanmeldungen heraus (UAC-Remoteeinschränkungen); sie funktionieren nur mit `LocalAccountTokenFilterPolicy = 1` oder als integrierter Administrator – beides schwächt das Ziel, also besser ein Domänenkonto. |
| Nur WinRM: voller Sprachmodus | PowerShell darf für dieses Konto auf dem Ziel nicht im eingeschränkten Sprachmodus laufen (AppLocker/WDAC); dasselbe gilt auf dem Server für dessen Dienstkonto. |

Es braucht **keine** domänenweiten Rechte: nicht *Domänen-Admins*, keine Rechte auf dem Server, keine lokale oder
Remotedesktop-Anmeldung, keine Anmeldung als Dienst oder Stapelverarbeitungsauftrag (Letzteres nur für Remote-Befehle
als Konto der Zugangsdaten, siehe unten). Mit welcher Identität ein Job läuft, hängt vom Transport ab:

- **SMB + Dienst**: Der Server nutzt das Konto nur für den Netzwerkzugriff (`LOGON32_LOGON_NEW_CREDENTIALS` – Kopieren
  nach `ADMIN$`, Dienststeuerung). Auf dem Ziel läuft der Runner als Lokales System; Schritte mit *angemeldeter
  Benutzer* laufen in der Sitzung des dort angemeldeten Benutzers, nie als dieses Konto.
- **WinRM**: PowerShell-Remoting meldet sich mit dem Konto an, und der Runner läuft als dieses Konto in dieser
  Remote-Sitzung.
- **Remote-Befehl oder Paket-Schritt als Konto der Zugangsdaten**: Der Runner (als Lokales System, über SMB oder den Agenten) meldet das
  Konto selbst als Stapelverarbeitung an, wie eine geplante Aufgabe: mit dessen Profil und eigenem Netzwerkzugriff,
  etwa auf Freigaben. Benutzer und Passwort bekommt er verschlüsselt mit einem Schlüssel, den er nur für diesen Job
  erzeugt; im Klartext stehen sie weder im Job-Ordner noch im Netz. Das Konto braucht das Recht *Anmelden als
  Batchauftrag*, das Administratoren von Haus aus haben. Über WinRM läuft der Befehl als das Konto der Remote-Sitzung,
  ohne Zugriff auf Freigaben.

So oder so meldet sich das Konto nie interaktiv an und erscheint nie als Hauptbenutzer (als Zugangsdaten hinterlegte
Konten sind ohnehin ausgenommen).

**Was die Zielrechner brauchen**

| Transport | Einstellungen |
|---|---|
| SMB + Dienst | Eingehend TCP 445 vom Server (Firewall-Gruppe *Datei- und Druckerfreigabe*), Dienst *Server* (`LanmanServer`) läuft, administrative Freigabe `ADMIN$` vorhanden (nicht per `AutoShareWks = 0` auf Clients oder `AutoShareServer = 0` auf Windows Server abgeschaltet). Den Dienststeuerungs-Manager erreicht der Server über RPC: zuerst direkt (TCP 135 und dynamische Ports, Firewall-Gruppe *Remotedienstverwaltung*), sonst über die Named Pipe auf Port 445 – 445 zu öffnen reicht, die RPC-Gruppe zu öffnen spart eine Verzögerung. |
| WinRM | PowerShell-Remoting aktiviert (`Enable-PSRemoting` oder die Gruppenrichtlinie *Remoteserververwaltung über WinRM zulassen*), eingehend TCP 5985 vom Server. Der Server verbindet sich per Name mit Kerberos; für Adressen oder Rechner außerhalb der Domäne bräuchte der Server *TrustedHosts*, das nicht für dich eingerichtet wird. |
| Beide | .NET Framework 4.8 für den kleinen Runner. Vor jedem Job prüft der Server die Version auf dem Rechner; ohne 4.8 nimmt er den eigenständigen .NET-10-Runner (64 Bit, ab Windows Server 2012 bzw. Windows 10 1607), sonst meldet er das fehlende Framework, statt den Runner zu starten. Die Erreichbarkeitsprüfung versucht zuerst TCP 445 und nur wenn der nicht antwortet 5985; „erreichbar“ heißt also nicht, dass WinRM offen ist. |

**Empfohlene Einrichtung**

1. Einen eigenen Domänenbenutzer anlegen, z. B. `svc-inventory-scan`, mit langem Zufallskennwort. Kein persönliches
   Konto und keines, von dem andere Systeme abhängen: Endpunktschutz mit automatischer Reaktion kann es sperren (siehe
   [Endpunktschutz](#endpunktschutz)).
2. Es in eine Domänengruppe aufnehmen, z. B. `Inventory-Clients-Admins`, und diese Gruppe per Gruppenrichtlinie in die
   lokalen *Administratoren* der Zielrechner eintragen (*Computerkonfiguration → Einstellungen →
   Systemsteuerungseinstellungen → Lokale Benutzer und Gruppen*, Aktion *Aktualisieren*, oder *Eingeschränkte Gruppen*
   / „Mitglied von“). Die Richtlinie nur mit den OUs der zu verwaltenden Rechner verknüpfen – nicht mit den
   Domänencontrollern und nicht mit dem Inventory-Server.
3. In einer zweiten Richtlinie für dieselben OUs verweigern, was es nicht braucht: *Lokal anmelden verweigern* und
   *Anmelden über Remotedesktopdienste verweigern*. Die Netzwerkanmeldung bleibt erlaubt.
4. Die Firewall-Regeln aus der Tabelle oben nur für den Inventory-Server öffnen (*Remote-IP-Adresse* = der Server).
5. Das Konto unter *Zugangsdaten* als `DOMÄNE\svc-inventory-scan` hinterlegen und zum Standard machen. Zum
   Kennwortwechsel es im Verzeichnis und danach unter *Zugangsdaten* (oder über die API) ändern.
6. Mit *Scannen* an einem Rechner prüfen; die Fehlermeldungen nennen die Ursache (Zugriff verweigert = keine lokalen
   Adminrechte, Anmeldung fehlgeschlagen = Kennwort, RPC-Server nicht erreichbar = Firewall).

Sind gar keine Zugangsdaten hinterlegt, verbindet sich der Server mit seinem eigenen Dienstkonto. Auf einem
Domänenmitglied, das als Lokales System läuft, ist das das Computerkonto `DOMÄNE\SERVER$`, das dann die Rechte oben
bräuchte; auf einem Server außerhalb der Domäne gibt es kein Konto, dem die Ziele Rechte geben könnten. In beiden
Fällen besser ein Konto hinterlegen.

Die Active-Directory-Synchronisierung ist davon getrennt: Sie liest Computerkonten per LDAP mit dem Dienstkonto des
Servers oder den dort gewählten Zugangsdaten. Computerobjekte zu lesen braucht keine zusätzlichen Rechte – das darf
jeder Domänenbenutzer. Wake-on-LAN, der Fernzugriff (mit dem eigenen Konto des Operators von seinem PC aus) und der
Agent nutzen dieses Konto nicht.

### Endpunktschutz

Endpunktschutz-Produkte werten agentenlose Administration gern als laterale Bewegung, denn auf der Leitung sieht sie
genauso aus: Dateien nach `ADMIN$` kopiert, ein Dienst aus der Ferne gesteuert, PowerShell von einem Dienst gestartet.
Drei Dinge halten die Sicherheitskonsole ruhig, ohne echte Angriffe zu verdecken:

1. **Den Agenten bevorzugen**, wo Meldungen stören. Er verbindet sich ausgehend und braucht weder `ADMIN$` noch
   Dienststeuerung aus der Ferne. Rechner auswählen und *Agent installieren* wählen; nur diese eine Installation läuft
   noch über den agentenlosen Weg.
   Unter *Einstellungen → Scannen und Erreichbarkeit → Agentenloser Zugriff* lässt sich das erzwingen: auf die Installation des Agenten beschränkt
   oder ganz abgeschaltet erreichen Scans, Verteilungen und Zeitpläne keine Rechner ohne Agent mehr.
2. **Ein fester Fußabdruck.** Dienstname (`InventoryRunner`), Pfad (`%SystemRoot%\Inventory\Runner\`) und Dateiname
   (`InventoryRunner.exe`) ändern sich nie, und der Dienst wird einmal je Rechner angelegt statt einmal je Job. Der
   erste Job auf einem Rechner und der erste nach einem Server-Update (neuer Runner) können weiterhin eine Meldung
   auslösen.
3. **Eine eng gefasste Freigabe** im eigenen Produkt, beschränkt auf alles zusammen: den Inventory-Server als
   Quellgerät, den Ordner `%SystemRoot%\Inventory\` und den Dienstnamen `InventoryRunner`. In Microsoft Defender for
   Endpoint ist das eine Regel zur Warnungsunterdrückung, angelegt aus einer der Meldungen, mit diesen Bedingungen.
   Nicht das Anlegen von Diensten aus der Ferne allgemein unterdrücken und den Ordner nicht vom Virenscan ausnehmen –
   dort landen Paketdateien.

Produkte mit automatischer Reaktion belassen es nicht bei Meldungen: sie können das für den Zugriff verwendete Konto
deaktivieren und die beteiligten Rechner isolieren. Solange keine Freigabe eingerichtet ist, agentenlose Jobs nicht
mit einem Konto ausführen, von dem andere Systeme abhängen, und das Werkzeug zuerst an wenigen Rechnern ausprobieren.

[docs/defender.de.md](docs/defender.de.md) enthält die Schritte für Microsoft Defender for Endpoint: was die
Meldungen bedeuten, ein PowerShell-Skript, das die Runner-Datei über ihren Hash freigibt (er steht unter
*Einstellungen*), und wie sich die Verhaltensmeldungen im Portal abstimmen lassen.

Releases, die mit einem Release-Zertifikat gebaut wurden, sind mit dem selbstsignierten Zertifikat des Projekts
signiert (siehe [Aktualisieren](#aktualisieren)); frühere sind unsigniert. Eine Regel nach Zertifikat greift erst, wenn die eigenen Rechner diesem Zertifikat
vertrauen; bis dahin den Runner über seinen Hash freigeben. PowerShell-Schritte laufen als
`powershell.exe -ExecutionPolicy Bypass -File <Skript im Job-Verzeichnis>`; Regeln, die auf den Bypass-Schalter
anspringen, melden sie weiterhin.

### Agent

Für Rechner, die der Server nicht direkt erreicht (Notebooks unterwegs, andere Netze, kein SMB-/WinRM-Weg), gibt es
denselben Runner als dauerhaften Windows-Dienst. Er spricht immer nur *zum* Server – der Server verbindet sich nie zum
Agenten.

Das Ergebnis eines Jobs geht nicht verloren, wenn der Server in dem Moment nicht erreichbar ist: der Agent behält es
und liefert es nach, sobald der Server wieder antwortet – bis zu sieben Tage lang. Wurde der Server neu gestartet,
während der Job lief, zeigt das Deployment den Rechner zunächst als fehlgeschlagen („der Server wurde während der
Ausführung beendet“), bis das Ergebnis eintrifft und das ersetzt.

Ein Paket mit einem **Neustart** mittendrin hängt ebenfalls nicht vom Server ab: Der Agent behält die restlichen
Schritte samt Dateien und macht selbst weiter, sobald der Rechner neu gestartet ist – auch auf einem Notebook, das
ohne Verbindung zum Server wieder hochfährt. Das Deployment zeigt „Neustart – der Agent setzt … selbst fort“, bis das
Ergebnis eintrifft. Wird das Deployment in der Zwischenzeit abgebrochen, macht das eine bereits gelaufene Fortsetzung
nicht rückgängig; ihr Ergebnis wird verworfen.

**So funktioniert er**

| | |
|---|---|
| Dienst | `InventoryAgent` („Inventory Agent“), läuft als **Lokales System**, Starttyp Automatisch, Wiederherstellung: Neustart nach 5 s / 60 s / 5 min |
| Dateien | `%ProgramFiles%\Inventory Agent` – der Runner (`InventoryRunner.exe`, .NET Framework 4.8 oder die eigenständige .NET-10-Datei, je nachdem, welcher ihn installiert hat), `agent.json` (Server-Adresse + Anmeldegeheimnis), `agent.key` (eigener Schlüssel des Agenten), `agent.version` (Hash der installierten Runner-Dateien), `agent.log`; der Ordner ist nur für SYSTEM und Administratoren lesbar |
| Anmeldung | Beim ersten Start schickt der Agent Anmeldegeheimnis und Rechnernamen an `POST /api/agent/enroll`. Der Server prüft das Geheimnis, legt den Rechner an, falls unbekannt (Abgleich über den Kurznamen, ein unter FQDN eingetragener Rechner wird wiederverwendet), erzeugt einen zufälligen 256-Bit-Schlüssel, speichert nur dessen SHA-256-Hash und gibt den Schlüssel einmalig zurück. Der Agent legt ihn in `agent.key` ab und schickt das Geheimnis nie wieder. |
| Authentifizierung | Jede weitere Anfrage trägt den Kopf `X-Agent-Key: <Schlüssel>`. Der Server sucht den Hash; ein unbekannter Schlüssel (Rechner gelöscht, Agent entfernt) ergibt 401, der Agent löscht `agent.key` und meldet sich mit dem Geheimnis neu an. |
| Abfrage | `POST /api/agent/poll` ist ein Long-Poll: Der Server hält die Anfrage bis zu 50 s offen und antwortet `204`, wenn kein Job kam; der Agent fragt sofort erneut. Ein Job wird so innerhalb einer Sekunde abgeholt, mit einer offenen HTTP-Anfrage je Rechner statt Dauerfeuer. Jede Abfrage aktualisiert „letzter Kontakt“; die Oberfläche zeigt den Agenten als verbunden, solange der letzte Kontakt keine 5 Minuten zurückliegt. Mit jeder Abfrage nennt der Agent die Jobs, die er hat (laufende und solche, deren Ergebnis noch nicht abgeliefert ist): Ein ausgegebener Job, der dort fehlt und zu dem sich der Agent nie gemeldet hat, kam nicht an (die Antwort ging verloren, etwa während das VPN neu verband), und wartet wieder auf ihn, statt in sein Zeitlimit zu laufen. |
| Job-Ausführung | Das Job-Manifest kommt mit der Antwort der Abfrage; Paketdateien werden einzeln geholt (`GET /api/agent/jobs/{id}/files/{n}`) in einen Job-Ordner unterhalb des Agentenordners. Derselbe `JobExecutor` wie im agentenlosen Betrieb führt die Schritte als Lokales System aus (bzw. in der Sitzung des angemeldeten Benutzers, wenn so eingestellt). Fortschrittszeilen gehen jede Sekunde an den Server (`POST …/progress`), und mindestens alle 15 s auch dann, wenn ein Schritt nichts ausgibt: So weiß der Server, dass der Agent noch arbeitet, und „letzter Kontakt“ bleibt aktuell; ein Schritt als Konto der Zugangsdaten bekommt Benutzer und Passwort einmal je Job, verschlüsselt mit dem Schlüssel des Runners (`POST …/secret`); das Ergebnis kommt am Ende (`POST …/result`, bis 64 MB für große Scans), danach wird der Job-Ordner gelöscht. |
| Zeitlimits | Der Agent arbeitet einen ändernden Job nach dem anderen ab (Installieren, Deinstallieren, Befehle, Skripte …) und daneben je einen lesenden – einen Scan, eine Abfrage von Protokolldateien oder Ereignisprotokollen oder das Wecken –, die so nicht auf eine lange Installation warten. Ein Job, der den Rechner neu startet oder den Agenten entfernt, läuft allein: Er beginnt, wenn der lesende Job fertig ist, und daneben läuft nichts; hat er den Neustart angestoßen, nimmt der Agent bis zum Neustart keinen neuen Job mehr an (höchstens 5 Minuten über die Wartezeit des Neustarts hinaus). Holt kein Agent den Job innerhalb von 2 Minuten ab, gilt der Rechner als nicht erreichbar (Deployments mit „Offline-Rechner nachholen“ versuchen es später erneut) – oder der Server stellt ihn mit eingeschaltetem Ausweichen über SMB oder WinRM zu (siehe [So funktioniert der Zugriff](#so-funktioniert-der-zugriff)). Arbeitet der Agent an einem anderen Job derselben Art und meldet sich dazu, wartet der neue Job stattdessen (das Deployment-Protokoll zeigt „Warte: Der Agent arbeitet an einem anderen Job …“); die 2 Minuten zählen ab dem Ende dieses Jobs. Läuft der andere Job über sein eigenes Zeitlimit hinaus, scheitert der neue mit „Agent beschäftigt“. Lesende Jobs warten auf einen anderen lesenden nur die üblichen 2 Minuten und scheitern dann mit „Agent beschäftigt“ – der nächste Scan holt es nach. Ein Agent einer älteren Version arbeitet einen Job nach dem anderen ab, bis er sich aktualisiert hat; das tut er, sobald nichts läuft. Während ein Job läuft, wartet der Server die Summe der Schritt-Zeitlimits plus Reserve ab. Verstummt ein Download (etwa weil das VPN abreißt), fragt der Agent nach einer Minute neu und setzt an der Abbruchstelle fort; er gibt auf, wenn etwa 10 Minuten lang nichts mehr ankam. Auch der Rest eines Jobs nach einem Neustart zählt als laufender Job: Der Agent meldet sich dazu, und andere Jobs warten darauf. |
| Abbrechen | Ein abgebrochener Job erreicht den Agenten mit seiner nächsten Meldung zum Job (binnen 15 s, auch während er die Paketdateien herunterlädt): Er bricht den laufenden Schritt ab, überspringt die übrigen und liefert sein Ergebnis, das zeigt, wie weit der Job kam. Ein Job, den der Agent noch nicht abgeholt hat, wird zurückgezogen und startet nie. Kommt binnen 30 s keine Antwort (Agent weg, oder einer, der sich noch nicht aktualisiert hat und den Abbruch übergeht), gilt der Rechner trotzdem als abgebrochen. |
| Selbstaktualisierung | Die Abfrage enthält den Hash der installierten Runner-Dateien. Liefert der Server einen anderen Runner aus (nach einem Server-Update), kommt statt eines Jobs ein Update-Angebot: Der Agent lädt erst alle Dateien in einen Zwischenordner, tauscht sie dann aus (laufende Dateien werden zu `*.old` umbenannt und beim nächsten Start gelöscht), schreibt den neuen Hash und beendet sich mit Code 3 – die Wiederherstellung des Dienstes startet ihn binnen Sekunden mit den neuen Dateien neu. Wartende Jobs bleiben so lange in der Warteschlange. |
| Fehler | Bei jedem Fehler (Server nicht erreichbar, ungültige Antwort) protokolliert der Agent in `agent.log` und versucht es nach 30 s erneut, beliebig oft; denselben Fehler höchstens einmal je Stunde. `agent.log` beginnt ab 1 MB neu, das vorige bleibt als `agent.log.1`. |

**Was die Kommunikation braucht**

- **Richtung und Ports:** nur ausgehend, vom Client zur Server-Adresse aus *Einstellungen → Agenten*
  (z. B. `https://inventory.firma.local:5100`). Kein eingehender Port, keine Firewall-Regel und kein SMB/WinRM auf dem
  Client. Der Port des Servers (Standard 5100) muss aus den Client-Netzen erreichbar sein (Firewall-Regel auf dem
  Server; das Setup kann sie anlegen).
- **HTTPS:** Über diesen Kanal erhält der Agent Befehle, die er als Lokales System ausführt. Bietet der Server HTTPS an
  (siehe [HTTPS](#https)), wechselt jeder Agent von selbst: Die Antwort auf seine nächste Anfrage enthält die
  HTTPS-Adresse und einen Pin des Serverzertifikats (SHA-256 über seinen Schlüssel). Der Agent probiert die Adresse mit
  seinem Schlüssel aus; klappt das, speichert er Adresse und Pin in `agent.json` (`secureUrl`, `certificatePins`) und
  verbindet sich dorthin. Er nimmt das Zertifikat an, wenn das System ihm vertraut (Windows-Zertifikatspeicher,
  Systemschlüsselbund von macOS) oder wenn der Schlüssel zum Pin passt – das selbstsignierte Zertifikat geht also, ohne
  es zu verteilen. Einen Schalter „jedes Zertifikat akzeptieren“ gibt es nicht. Hat ein Agent
  HTTPS, geht sein Schlüssel nicht mehr unverschlüsselt hinaus: Außerhalb des Firmennetzes (VPN noch nicht verbunden)
  kann unter der installierten Adresse jemand anderes antworten. Scheitert die HTTPS-Adresse dreimal hintereinander,
  fragt der Agent die installierte `http://`-Adresse nur – ohne seinen Schlüssel – nach der aktuellen HTTPS-Adresse und
  wechselt nur, wenn sie auf demselben Rechner liegt und ihr Zertifikat zum Pin passt, den er schon hat, oder dem System
  vertraut ist (über HTTP angebotene Pins zählen nicht). Abfragen, Anmelden und Updates über HTTP gibt es danach nicht
  mehr. Einen neuen Port findet er so; eine Adresse, die nicht ging, probiert er frühestens nach einer Stunde wieder. Ein
  erneuertes selbstsigniertes Zertifikat behält Schlüssel und Pin; ein Zertifikat mit neuem Schlüssel, dem das System
  nicht vertraut (etwa einer internen CA auf Macs ohne deren Stammzertifikat), schneidet die Agenten ab, bis sie neu
  installiert sind. Eine `https://`-Agentenadresse unter *Einstellungen* ist geprüft wie die gelernte und bleibt ein
  vollwertiger Rückfall. Wird HTTPS wieder abgeschaltet, sind die Agenten, die es schon nutzen, abgeschnitten, bis sie
  neu installiert sind: Eine unverschlüsselte Antwort kann sie nicht zurück zu HTTP schicken. Neue Installationen
  (Setup, Installationsskripte, Mac-Paket, agentenloser Installationsjob) bekommen HTTPS-Adresse und Pin gleich mit. *Einstellungen →
  HTTPS* zeigt, wie viele Agenten schon über HTTPS kommen, die Rechnerdetails zeigen es je Rechner. Unter Windows wird
  TLS 1.2 erzwungen.
- **Proxy:** Der Agent läuft als Lokales System und nutzt die WinHTTP-Proxyeinstellungen des Rechners (`netsh winhttp
  set proxy …`), nicht den Browser-Proxy eines Benutzers. Ein direkter Weg zum Server ist am einfachsten.
- **Namensauflösung:** Der Client muss den Hostnamen der Server-Adresse auflösen (DNS oder `hosts`). Der Server muss den
  Client gar nicht auflösen.
- **Anmeldegeheimnis:** steht unter *Einstellungen → Agenten* und wird vom Installationsjob in `agent.json`
  geschrieben. *Geheimnis erneuern* sperrt nur neue Anmeldungen – bereits angemeldete Agenten arbeiten mit ihren
  Schlüsseln weiter. `agent.json` und `agent.key` sind wie ein Passwort zu behandeln; deshalb ist der Agentenordner
  abgeschottet.
- **Die Agenten-Schnittstelle ist von der Benutzeranmeldung unabhängig** (Windows/OIDC/API-Tokens): `/api/agent/*`
  prüft allein den Schlüssel und ist der einzige Teil der API, der das tut.

**Einrichtung**

1. Unter *Einstellungen → Agenten* die Adresse eintragen, unter der die Rechner den Server erreichen (HTTPS
   empfohlen), und speichern.
2. Unter *Rechner* die Ziele auswählen und *Aktionen → Agent installieren* wählen. Die Installation selbst läuft
   agentenlos (SMB oder WinRM): Runner kopieren, `agent.json` und `agent.version` schreiben, Dienst anlegen und
   starten.
   **Ohne agentenlosen Weg:** *Einstellungen → Agenten → Agent-Setup herunterladen* liefert ein ZIP mit dem Runner,
   seiner Konfiguration und `Install-Agent.cmd`. Auf eine Freigabe entpacken und `Install-Agent.cmd` als
   Computer-Startskript einer Gruppenrichtlinie oder über eine vorhandene Softwareverteilung ausführen (als
   Administrator oder Local System). Auf einem Rechner, der den Agenten schon hat, kehrt das Skript sofort zurück –
   der Agent aktualisiert sich selbst vom Server –, es kann also zugewiesen bleiben; `Install-Agent.cmd --force`
   installiert neu. Das ZIP enthält das Anmeldegeheimnis: die Freigabe nur für die Rechner lesbar machen, die es
   brauchen (z. B. *Domänencomputer*), und das Geheimnis unter *Einstellungen* erneuern, falls es in falsche Hände
   geraten ist.
   **Vom neuen Rechner aus:** unter *Einstellungen → Agenten → Download-Seite ohne Anmeldung* öffnet ein
   Administrator die Seite `<Server-Adresse>/agent` für eine Stunde, einen Tag, eine Woche oder dauerhaft. Im Browser
   eines neuen Rechners geöffnet bietet sie das Setup, fertig für diesen Server eingerichtet, und einen einzeiligen
   Befehl für eine PowerShell mit Administratorrechten (`irm <Server-Adresse>/agent/install.ps1 | iex`), der es
   herunterlädt, entpackt und installiert. Niemand muss sich anmelden. Solange die Seite offen ist, kann jeder, der
   den Server erreicht, das Setup mit dem Anmeldegeheimnis holen und einen Rechner anmelden – auch unter dem Namen
   eines vorhandenen, der dann dessen Jobs bekäme. Deshalb: nur so lange öffnen wie nötig, oder den Port des Servers
   per Firewall auf die Netze beschränken, die ihn brauchen; jeder Download steht mit der Herkunftsadresse im
   Protokoll, ebenso jede Anmeldung eines Agenten. Geschlossen antwortet die Seite mit 404.
3. Sobald sich der Dienst angemeldet hat, steht der Rechner auf Transport „Agent“ (grüner Chip „Agent“). Je Rechner
   lässt sich der Transport wieder auf SMB oder WinRM stellen; der Agent fragt trotzdem weiter ab.

**Agent entfernen:** *Agent entfernen* unter *Rechner bearbeiten* oder *Aktionen → Agent entfernen* für mehrere Rechner
(Windows und Mac). Der Agent meldet zuerst das Ergebnis, fragt keine Jobs mehr ab und deinstalliert sich dann selbst (unter
Windows aus einer Kopie des Runners außerhalb seines Ordners, auf dem Mac durch Entladen seines LaunchDaemons); der Server
verwirft seinen Schlüssel und setzt den Transport zurück. Scheitert der Auftrag, wird nichts vergessen. Von Hand:
`InventoryRunner.exe --uninstall-agent` aus einer Kopie außerhalb des Agent-Ordners ausführen (z. B. von der
Setup-Freigabe) oder den Dienst beenden und löschen (`sc stop InventoryAgent`, `sc delete InventoryAgent`, Ordner löschen),
danach „Agent vergessen“ wählen – das verwirft nur den Schlüssel auf dem Server; ein noch laufender Agent würde sich mit dem
Geheimnis einfach neu anmelden.

Nach einem Server-Update aktualisieren sich die Agenten selbst (siehe oben); nichts muss neu verteilt werden.

**Fehlersuche:** `agent.log` im Agentenordner zeigt Anmeldung, Fehler und Updates. `InventoryRunner.exe --agent-console`
dort (als Administrator, bei gestopptem Dienst) führt dieselbe Schleife in der Konsole aus. Das Protokoll des Servers
hält jede Anmeldung mit Rechnername, Version und Absenderadresse fest.

### Macs

Macs werden von einem kleinen Agenten für macOS inventarisiert (Apple Silicon und Intel, eine eigenständige Datei ohne
.NET auf dem Mac). Wie der Windows-Agent verbindet er sich nur *zum* Server und aktualisiert sich nach einem Server-Update
selbst.

**Was erfasst wird:** Modell (auf Apple Silicon mit Verkaufsnamen), Seriennummer, Chip bzw. Prozessor, Arbeitsspeicher,
macOS-Version und Build, letzter Start, angemeldeter Benutzer, IP-Adresse der Standardroute, Programme in `/Applications`
und in `~/Applications` der Benutzer (mit Version, Entwickler aus der Signatur, Datum, **Herkunft** – Apple, App Store,
verifizierter oder unbekannter Entwickler – und **Architektur**, z. B. *nur Intel (Rosetta)*), **Installer-Pakete**
(`.pkg`-Belege ohne die von Apple, Updates eines Pakets einmal) und **Homebrew**-Formeln und -Casks (Reiter *Pakete*),
Volumes, Netzwerkkarten, Grafik, Bildschirme, SSD, Akku, Drucker, lokale Benutzer (mit letzter Anmeldung und
Kennwortalter) und Administratoren sowie die Sicherheitseinstellungen **FileVault**, **Firewall** (und Tarnmodus),
**Gatekeeper**, **System Integrity Protection** und die automatische Update-Suche.

**macOS-Unterstützung:** Die Übersicht eines Macs zeigt die letzte macOS-Version, die sein Modell bekommt (Intel-Macs enden
spätestens mit macOS 26; Apple Silicon bekommt die aktuelle), ob ein Upgrade möglich ist und ob die installierte Version
noch Sicherheitsupdates erhält. Letzteres ist eine Schätzung nach Apples üblichem Vorgehen (die aktuelle Version und die
zwei davor), keine Zusage. Sammlungen können *macOS ohne Sicherheitsupdates*, *Mac mit reinen Intel-Apps (Rosetta)* und
*Mac mit Apps unbekannter Entwickler* verwenden; Berichte haben passende Spalten. Änderungen erscheinen wie
bei Windows im Verlauf; die Plattform lässt sich in Sammlungen („Plattform = macOS") und Berichten verwenden.

**Für Macs noch nicht:** Befehle, Pakete und Verteilungen, macOS-Updates und Fernzugriff. Inventory überspringt Macs bei
diesen Aktionen mit einem Hinweis, und der Server lehnt solche Jobs für Macs ab.

**Installation** – das Installationsskript oder das Installationspaket legt den Agenten passend zur Architektur unter
`/Library/Application Support/Inventory Agent` ab (nur für root lesbar) und startet ihn als LaunchDaemon `inventory.agent`:

- **Von Hand:** die Download-Seite öffnen (*Einstellungen → Agenten → Download-Seite ohne Anmeldung*) und den dort
  angezeigten Befehl im Terminal ausführen: `curl -fsSL <Server-Adresse>/agent/macos/install.sh | sudo bash`. `sudo`
  braucht ein Konto mit Administratorrechten auf dem Mac; ein Standardbenutzer kann den Agenten so nicht installieren.
- **Per MDM:** *Einstellungen → Agenten → macOS-Installationsskript herunterladen* und als Shell-Skript zuweisen (Intune:
  *Geräte → macOS → Skripts*, als root; Jamf: eine Richtlinie mit dem Skript). Das Skript enthält das Anmeldegeheimnis
  und holt den Agenten damit; die Download-Seite muss dafür nicht offen sein. Der Mac muss den Server erreichen, während
  das Skript läuft.
- **Per MDM, auch für Macs außerhalb des Büros:** *Einstellungen → Agenten → macOS-Paket (.pkg) herunterladen*. Das Paket
  bringt den Agenten für Apple Silicon und Intel mit und installiert ohne Verbindung zum Server; der Agent meldet sich
  an, sobald der Mac den Server erreicht (Büro, VPN), und versucht es bis dahin alle 30 Sekunden. Intune: *Apps → macOS →
  macOS-App (PKG)*, *App-Version ignorieren* = Ja (der Agent aktualisiert sich selbst); Jamf: eine Richtlinie mit dem
  Paket. Das Paket ist nicht signiert: Es ist für das MDM gedacht, das es mit `installer` installiert; per Doppelklick
  blockiert es Gatekeeper. Es enthält das Anmeldegeheimnis – wer das Geheimnis erneuert, sperrt Macs aus, die das Paket
  schon bekommen, sich aber noch nicht angemeldet haben.
- **Entfernen:** *Agent entfernen* unter *Rechner bearbeiten* oder als Aktion für mehrere Rechner; von Hand dasselbe
  Skript mit `--uninstall` (z. B. `curl … | sudo bash -s -- --uninstall`), danach *Agent vergessen* unter *Rechner
  bearbeiten*. Beides entfernt auch den Paketbeleg; ist der Mac in Intune noch als *Erforderlich* für das Paket
  zugewiesen, installiert Intune es wieder – also vorher die Zuweisung entfernen.

Ein Mac meldet sich unter seinem lokalen Hostnamen an (`scutil --get LocalHostName`, z. B. `Maxs-MacBook-Pro`) und wird an
seiner Seriennummer wiedererkannt, auch nach einer Umbenennung. Den Eintrag eines gleichnamigen Windows-Rechners übernimmt
er nie; eine solche Anmeldung wird abgelehnt und protokolliert. Über HTTPS vertraut der Mac-Agent dem Serverzertifikat
wie der Windows-Agent über den Pin; nur das Installationsskript (`curl`) braucht ein Zertifikat, dem der Mac vertraut –
beim selbstsignierten Zertifikat bleibt die Agentenadresse auf `http://`, der Agent wechselt danach selbst. `agent.log` im Agent-Ordner
zeigt, was der Agent tut; `sudo "/Library/Application Support/Inventory Agent/inventory-agent" --collect` gibt das
Inventar aus, ohne es zu senden.

### Fernzugriff

In der Rechnerliste und auf der Detailseite gibt es das Menü *Fernzugriff*:

| Weg | Was gestartet wird | Voraussetzung auf den Rechnern |
|---|---|---|
| Remoteunterstützung anbieten | `msra.exe /offerRA <Rechner>` | Richtlinie „Remoteunterstützung anbieten konfigurieren“, Firewall-Gruppe „Remoteunterstützung“ |
| Sitzung spiegeln | `mstsc.exe /v:<Rechner> /shadow:<Sitzung> /control`; die Sitzungsnummer stammt aus dem letzten Scan | Richtlinie „Regeln für Remotesteuerung von Remotedesktopdienste-Benutzersitzungen festlegen“, Firewall-Regeln „Remotedesktop – Schatten“ |
| Remotedesktop | `mstsc.exe /v:<Rechner>` | Remotedesktop aktiviert |
| TeamViewer / AnyDesk | das Programm über dessen eigenen Link mit der beim Scan erfassten Geräte-ID | Programm auf beiden Seiten installiert |

Damit die ersten drei per Klick starten, braucht der Admin-PC einmalig den **Starter** (`InventoryLauncher.exe`, wenige
Kilobyte): im Menü unter „Starter einrichten“ herunterladen, an einem festen Ort ablegen und einmal doppelklicken. Er
trägt sich für das Benutzerkonto als Ziel für `inventory://`-Links ein (ohne Adminrechte). Für mehrere Admin-PCs gibt
es unter *Rechner → Aktionen* „Starter für Fernzugriff installieren“ (nach `%ProgramFiles%\Inventory Launcher`, für
alle Benutzer). Der Starter nimmt nur diese drei Aktionen an, prüft Rechnername und Sitzungsnummer und startet
ausschließlich `msra.exe` und `mstsc.exe` aus System32 – andere Webseiten können über den Link nichts anderes auslösen.

Ohne Starter zeigt derselbe Dialog die Befehle zum Kopieren und bietet Remotedesktop als `.rdp`-Datei an.

Jeder Aufruf steht im Protokoll. Antwortet unter dem eingetragenen Namen ein anderer Rechner, warnt das Menü.

### Active Directory

Die Synchronisation (*Einstellungen → Active Directory*) legt Computerkonten als Rechner an und gleicht vorhandene ab:

- **DNS-Name**: jeder Lauf speichert den vollen DNS-Namen (`dNSHostName`) des Kontos. Scans, Erreichbarkeitsprüfung,
  Deployments und Fernzugriff verbinden sich über diesen Namen – `pc-01.corp.example` –, auch wenn der Eintrag als
  `pc-01` geführt wird; er wird auch dort aufgelöst, wo kurze Namen es nicht werden, z. B. über VPN oder aus dem
  Homeoffice. Ohne Verzeichnis stammt der Name vom Agenten (bei der Anmeldung) oder aus dem ersten Scan eines
  Domänenmitglieds. Ein Eintrag, der selbst als DNS-Name oder Adresse eingetragen wurde, gilt wie eingetragen, und ein
  DNS-Name, dessen Rechnerteil nicht zum Rechner passt, wird ignoriert. Die Rechnerseite zeigt den verwendeten Namen
  als „DNS-Name“.
- **Deaktivierte Computerkonten ausschließen** (Standard: an): deaktivierte Konten werden nicht angelegt; ist ein
  vorhandener Rechner im Verzeichnis deaktiviert, gilt er als nicht mehr gefunden.
- **Ausschlüsse**: eine Regel je Zeile – eine Organisationseinheit (`OU=Test,OU=Clients,DC=corp,DC=example`, samt allen
  Einheiten darunter) oder ein Namensmuster mit `*` und `?` (`KIOSK-*`). Passende Konten werden wie deaktivierte
  behandelt: Sie werden nicht angelegt, und Rechner, die schon in der Liste stehen, gelten als nicht mehr gefunden. Die
  Vorschau zeigt, wie viele Konten die Regeln ausschließen.
- **Vermutlich außer Betrieb**: Rechner, deren Konto sich eine einstellbare Zeit nicht an der Domäne angemeldet hat
  (Standard 90 Tage, mindestens 30, weil das Verzeichnis die letzte Anmeldung nur etwa alle zwei Wochen abgleicht;
  0 = aus) und die das Inventory in dieser Zeit auch selbst nicht gesehen hat – nicht online, kein Scan, keine
  Agent-Meldung –, werden markiert: Chip in der Rechnerliste, Ansicht *Vermutlich außer Betrieb*, Kachel in der
  Übersicht, Hinweis auf der Rechnerseite, Regelfeld für Sammlungen und Berichtsspalte. Gelöscht wird nichts; die
  Markierung verschwindet, sobald der Rechner wieder antwortet.
- **Angaben aus dem Verzeichnis**: jeder Lauf speichert auch die Organisationseinheit, die Gruppen, in denen das
  Computerkonto direkt Mitglied ist, seine Beschreibung und seine letzte Anmeldung an der Domäne (das Verzeichnis
  gleicht diesen Wert nur etwa alle zwei Wochen ab). Sie stehen auf der Rechnerseite und im CSV-Export und lassen sich
  als Regeln für Sammlungen verwenden, z. B. „AD-Organisationseinheit enthält Laptops“ oder „AD-Gruppe ist gleich
  Pilot-Updates“.
- **Nicht mehr gefundene Rechner** werden als „nicht im AD“ gekennzeichnet (Filter in der Rechnerliste, Regelfeld für
  dynamische Sammlungen). Wahlweise löscht die Synchronisation sie, nachdem sie eine einstellbare Frist lang
  ununterbrochen gefehlt haben – samt Inventardaten und Verlauf.
- Von Hand angelegte Rechner, die das Verzeichnis nie gekannt hat, bleiben unberührt. Liefert das Verzeichnis gar keine
  Konten oder wären auffällig viele Rechner auf einmal zu löschen, ändert bzw. löscht der Lauf nichts und meldet das.

### Gestufter Rollout

Unter *Pilotgruppe* nimmt ein Deployment oder Zeitplan eine Sammlung, eine Wartezeit in Stunden und den Anteil an
Fehlern auf, der noch hinnehmbar ist. Von den gewählten Zielen laufen die Mitglieder dieser Sammlung zuerst; die
übrigen zeigen „wartet auf Pilotgruppe“.

- **Freigabe:** Sobald der letzte Rechner der Pilotgruppe fertig und die Wartezeit um ist, starten die übrigen von
  selbst. Die Fristen für Offline-Rechner und Wartungsfenster beginnen für sie neu.
- **Halt:** Sind mehr Rechner der Pilotgruppe fehlgeschlagen als zulässig, hält das Deployment an, sobald die
  Pilotgruppe fertig ist; die übrigen werden mit diesem Grund abgebrochen. Eine Alarmregel „Eine Verteilung endet mit
  Fehlern“ meldet das.
- **Pilotrechner offline:** Die Pilotgruppe gilt erst als fertig, wenn keiner ihrer Rechner mehr wartet. Einer, der
  aus bleibt, zählt nach Ablauf seiner Frist als fehlgeschlagen (drei Tage, mit Wartungsfenstern acht) – in die
  Pilotgruppe gehören also Rechner, die verlässlich an sind.
- **Von Hand:** Die Seite des Deployments zeigt den Stand und bietet „Übrige Rechner jetzt starten“, unabhängig von
  Wartezeit und Fehlern; „Abbrechen“ verwirft sie.

Gehört keines oder jedes der Ziele zur Pilotgruppe, startet alles zugleich. Ein Zeitplan, dessen Pilot-Sammlung
gelöscht wurde, läuft nicht und meldet den Fehler, statt an alle zu verteilen. Pflicht-Verteilungen (Auslöser „für
jedes Mitglied“) stufen nicht. Es gibt zwei Stufen, nicht mehr.

### Wake-on-LAN

Mit der Option „Ausgeschaltete Rechner wecken“ schickt ein Deployment oder Zeitplan jedem Ziel, das nicht
antwortet, ein Magic Packet und versucht es etwa zwei Minuten später erneut, danach bei jedem regulären Nachholen
(bis zu drei Tage lang). Ein Rechner, der aus bleibt, wird höchstens einmal je Stunde erneut geweckt – und nur,
solange sein Wartungsfenster offen ist, wenn das Deployment Fenster beachtet.

Das Paket geht an UDP-Port 9: als Broadcast in jedes Netz, an das der Server angeschlossen ist, an die
Broadcast-Adresse des zuletzt bekannten Subnetzes des Rechners und an seine zuletzt bekannte Adresse. Die
MAC-Adressen stammen aus dem letzten Scan (alle Adapter, die eine Adresse hatten); *Bearbeiten* auf der Rechnerseite
nimmt eine feste auf, für einen Rechner, der noch nie gescannt wurde oder über einen anderen Adapter aufwacht.

**Andere Subnetze.** Ein Broadcast des Servers endet meist am Router. Der Server bittet deshalb zusätzlich Rechner
mit Agent, das Paket in ihrem eigenen Netz zu senden: bis zu zwei je Ziel, ausgewählt unter den Agenten, die sich in
den letzten drei Minuten gemeldet haben und eine Adresse in dem Subnetz haben, in dem das Ziel zuletzt gesehen wurde.
Wecken funktioniert damit in jedem Subnetz, in dem mindestens ein Rechner mit Agent eingeschaltet ist – ein Server
oder ein PC, der an bleibt, genügt. Sind auf der Netzwerkkarte die *relevanten Netze* festgelegt, zählen Adressen
außerhalb davon nicht als Ort, an dem ein Rechner gesehen wurde: Ein Laptop, der zuletzt zu Hause gescannt wurde,
wird nicht über den Agenten eines Kollegen geweckt, dessen Router zu Hause dasselbe Netz verteilt. Ein Agent, der länger als eine Minute mit einem Job beschäftigt ist, sendet
nicht; die Bitte verfällt dann, statt den Rechner später zu wecken. Einzurichten ist nichts.

Was außerhalb von Inventory stimmen muss:

- Wake-on-LAN ist in der Firmware und in den Treibereinstellungen des Adapters eingeschaltet. Ist der Schnellstart
  von Windows eingeschaltet, wachen viele Geräte nur aus Standby oder Ruhezustand auf, nicht nach dem Herunterfahren.
- Der Rechner hängt am Kabel. Laptops im WLAN oder im Akkubetrieb wachen selten auf.
- In einem Subnetz ohne laufenden Agenten erhalten Rechner das Paket des Servers nur, wenn der Router gerichtete
  Broadcasts für dieses Subnetz weiterleitet (bei den meisten Routern ab Werk aus) oder solange der Router die
  Adresse des Rechners noch in seiner ARP-Tabelle hat. Die Subnetzmaske ist nach einem Scan mit dem aktuellen Runner
  bekannt; bis dahin wird /24 angenommen.

Gesendet heißt nicht aufgewacht: Wake-on-LAN kennt keine Antwort. Ob der Rechner gestartet ist, zeigt die
Erreichbarkeitsprüfung.

### Paketbibliothek

Die Action `.github/workflows/catalog.yml` liest täglich die Manifeste der in `catalog/apps.txt` aufgeführten Programme
aus dem [winget-Repository](https://github.com/microsoft/winget-pkgs) und schreibt `catalog.json` in den Branch
`catalog`: je Programm aktuelle Version, Download-Adresse des Herstellers, SHA-256 und Silent-Parameter. Der Server
lädt diese Datei (`Inventory:Catalog:Url`), zeigt sie unter *Paketbibliothek* an und lädt beim Import das Setup direkt
vom Hersteller; stimmt die Prüfsumme nicht, wird nichts übernommen.

`catalog/apps.txt` ist die Grundauswahl gängiger Programme, die für alle Benutzer installieren. Daneben erzeugt die Action
`winget.json`, einen Suchindex über das gesamte winget-Repository mit allen Programmen, die ein unbeaufsichtigt
installierbares MSI- oder EXE-Setup haben (`Inventory:Catalog:IndexUrl`). Die Suche der Paketbibliothek zeigt Treffer daraus
unter „Weitere Treffer aus winget“; sie lassen sich genauso importieren und aktuell halten. Diese Einträge sind unverändert
aus den Manifesten übernommen – vor dem Verteilen an einem einzelnen Rechner testen. Setups, die nur ins Benutzerprofil
installieren, erhalten beim Import den Kontext „angemeldeter Benutzer“.

Ältere Versionen: Der Import-Dialog bietet alle Versionen an, die das winget-Repository noch führt (je Programm höchstens
die 60 neuesten, `Inventory:Catalog:VersionsUrl`). Eine ältere Version wird als eigenständiges Paket „Name Version“
angelegt, das nie automatisch aktualisiert wird und neben dem aktuellen Paket bestehen kann. Nimmt der Hersteller ein
altes Setup vom Server, schlägt der Download fehl.

- Weitere Programme in die Grundauswahl: winget-ID in `catalog/apps.txt` ergänzen.
- Eigener Katalog: `Inventory:Catalog:Url` auf eine eigene Datei oder Adresse zeigen lassen (gleiches Format).
- Programme automatisch aktuell halten: beim Import die Sammlung „… veraltet“ anlegen lassen und einen Zeitplan
  einrichten, der das Paket regelmäßig auf diese Sammlung bereitstellt.

### PDQ-Deploy-Import

*Pakete › Aus PDQ importieren* öffnet den Import. Der Ablauf: Quelle wählen, *Vorschau*, Pakete auswählen,
Namenskonflikte lösen, *Importieren*. Die Vorschau zeigt die Pakete als Baum nach den PDQ-Ordnern, mit Schrittanzahl
und Warnungen zu allem, was sich nicht genau übernehmen lässt. Der PDQ-Ordner landet im Feld *Ordner* des Pakets; die
Paketliste lässt sich als Baum danach anzeigen.

![Pakete in der Baumansicht nach PDQ-Ordnern](docs/screenshots/de/packages-tree.png)

Quellen:

- **Vom PDQ-Server holen** (Standard, nur Administratoren, nur mit einem Inventory-Server unter Windows): PDQ-Server
  und hinterlegte Zugangsdaten angeben. Inventory liest die neueste Sicherung aus
  `C$\ProgramData\Admin Arsenal\PDQ Deploy\Backups`, auch gepackt (`.db.cab`, `.db.gz`); das Konto braucht Leserechte
  auf `C$`. Wurde der Sicherungsordner in PDQ geändert (*Preferences › Database*), den Pfad wie dort angezeigt unter
  *Sicherungsordner* eintragen, z. B. `D:\PDQ\Backups`. Ist die Sicherung älter als 7 Tage, warnt der Dialog: Was in
  PDQ seither geändert wurde, fehlt.
- **Datei hochladen:** der XML-Export (*Export Package* bzw. `PDQDeploy ExportPackages`) oder eine Kopie der Datenbank
  (`Database.db` aus einer Sicherung, nie die Datei des laufenden Servers). Beim XML-Export zusätzlich den UNC-Pfad
  angeben, für den `$(Repository)` steht; die Datenbank bringt ihn mit.

In PDQ gespeicherte Zugangsdaten werden aus keiner Quelle gelesen. Die geholte oder hochgeladene Datei wird nach dem
Lesen gelöscht.

Vor dem Import:

![PDQ-Import: Vorschläge aus der Paketbibliothek und ein Namenskonflikt](docs/screenshots/de/pdq-import-library.png)

- **Welche Pakete sind noch installiert?** vergleicht das Programm jedes Pakets mit der installierten Software aus den
  Scans von Inventory und optional aus PDQ Inventory (*PDQ Inventory vom selben Server einbeziehen* oder die
  *PDQ-Inventory-Datenbank* hochladen). Unter *Diese Pakete importieren:* lässt sich die Auswahl dann auf *auf Rechnern
  gefunden*, *nicht installiert* und *nicht prüfbar* einschränken. Pakete, die nur Skripte ausführen oder etwas
  deinstallieren, sind nicht prüfbar.
- **Paketbibliothek:** Für Pakete aus der PDQ-Bibliothek schlägt die Vorschau ein Paket aus der
  [Paketbibliothek](#paketbibliothek) mit demselben Programmnamen vor; es wird dann von dort angelegt und ist wie jedes Bibliothekspaket freigegeben, deshalb nur für Administratoren. Der Vorschlag lässt
  sich abwählen, dann wird das PDQ-Paket übernommen.
- **Installer in das Paket-Repository kopieren** (nur Administratoren): kopiert `.msi`, `.msp`, `.msu`, `.exe`, `.bat`, `.cmd` und `.ps1`
  samt Zusatzdateien ins Paket; bei *Include Entire Directory* den ganzen Ordner. Der Server liest dafür mit
  seinem eigenen Konto, das Leserechte auf der Freigabe braucht. Ohne diese Option starten die Zielrechner den Installer
  direkt von der Freigabe; dann brauchen die Computerkonten Leserechte.
- **Namenskonflikte:** je Paket *Umbenennen* (Vorschlag „Name (2)“), *Ersetzen* oder *Überspringen*, oder über *Bei
  Namenskonflikten für alle*. Ersetzen behält Id, Zeitpläne und Verweise des bestehenden Pakets; bis zur nächsten
  Freigabe holt *Vorigen Stand wiederherstellen* den alten Stand zurück, aber ohne Freigabe. Pakete aus der Paketbibliothek werden nicht
  ersetzt.

Importierte Pakete sind nicht freigegeben – vor dem Verteilen prüfen und freigeben. Nicht übernommen werden Ziellisten,
Zeitpläne, Verlauf und Zugangsdaten. Wo Inventory eine PDQ-Einstellung nicht abbilden kann, warnt die Vorschau und
übernimmt das Nächstliegende: Bei Registry-Bedingungen mit Wertvergleich bleibt nur die Prüfung des Schlüssels,
Betriebssystem-Bedingungen unterscheiden nicht zwischen Client und Server, und „Stop Deployment with Success“ fehlt.
Hintergrund und Zuordnung der Schritte: [docs/pdq-import.md](docs/pdq-import.md).

### Ausführungskontext

Befehle, PowerShell-Skripte und Installationen laufen standardmäßig als **Lokales System**. Für alles, was das
Benutzerprofil betrifft (HKCU, AppData, Netzlaufwerke), lässt sich je Schritt **Angemeldeter Benutzer** wählen: Der
Runner startet den Prozess dann in der aktiven Sitzung mit den Rechten dieses Benutzers. Ist niemand angemeldet, wird
der Schritt übersprungen. Das setzt voraus, dass der Runner als Lokales System läuft (SMB + Dienst oder Agent, nicht
WinRM). Skript und Paketdateien liegen dafür während des Laufs in einem für Benutzer lesbaren Ordner unter
`%ProgramData%\InventoryRunner` – in solche Schritte gehören deshalb keine Geheimnisse.

**Konto der Zugangsdaten** führt einen Befehl, ein Skript oder eine Installation als das Konto hinterlegter Zugangsdaten
aus, mit dessen Profil und eigenem Netzwerkzugriff – etwa um von einer Freigabe zu lesen, an die das Computerkonto
(Lokales System) nicht herankommt. Ohne Auswahl ist es das Konto, mit dem der Server den Rechner erreicht; je Schritt
lassen sich beliebige andere Zugangsdaten wählen, den Rechner erreicht der Server trotzdem mit den üblichen. Der Runner
erfragt verschlüsselt genau die Passwörter der Konten, als die Schritte des Jobs laufen
([Konto für den agentenlosen Zugriff](#konto-für-den-agentenlosen-zugriff)); Zugangsdaten, die ein Paket-Schritt nutzt, lassen sich nicht löschen. Das
Konto braucht auf dem Rechner das Recht *Anmelden als Batchauftrag*: Administratoren haben es von Haus aus, andere Konten
bekommen es per Gruppenrichtlinie oder über die Gruppe *Leistungsprotokollbenutzer*. Über WinRM kann ein Schritt nur als
das Konto laufen, das die Verbindung aufbaut; für ein anderes nimmt der Job SMB + Dienst oder den Agenten.

## Sprachen

Die Oberfläche folgt der Browsersprache (Deutsch oder Englisch) und lässt sich in der Kopfleiste umschalten; die Wahl
bleibt in einem Cookie. `Inventory:Language` legt die Standardsprache des Servers fest, die auch für Einträge aus
Hintergrundläufen gilt (Protokoll). Runner und Agent sprechen nur Englisch – ihre Meldungen sind technisch und werden
als Daten gespeichert.

**Eine Übersetzung ergänzen:** Alle Texte stehen englisch im Quelltext und werden über
`IStringLocalizer<SharedResource>` (Microsoft.Extensions.Localization) übersetzt. Für eine neue Sprache
`src/Inventory.Core/Resources/SharedResource.de.resx` nach `SharedResource.<kultur>.resx` kopieren (z. B.
`SharedResource.fr.resx`), die `<value>`-Elemente übersetzen und die `name`-Attribute (die englischen Texte) sowie die
Platzhalter `{0}` unverändert lassen. Nach dem Bauen erscheint die Sprache von selbst im Umschalter.
`tests/Inventory.Tests/LocalizationTests.cs` prüft, dass jeder im Code verwendete Text eine deutsche Übersetzung hat und
Platzhalter erhalten bleiben; für eine weitere Sprache lässt sich der Test entsprechend erweitern.

## Aufbau

| Projekt | Inhalt |
|---|---|
| `Inventory.Contracts` | Job-Manifest und Ergebnisformat (von Server und Runner genutzt) |
| `Inventory.Agent.Core` | Agent-Schleife für alle Plattformen: Anmeldung, Abfrage, Updates, Ergebnisse (netstandard2.0) |
| `Inventory.Agent.MacOS` | Agent für macOS: Inventar eines Macs (eigenständige Einzeldatei für osx-arm64 und osx-x64) |
| `Inventory.Core` | Modell, Regeln, Schnittstellen, Übersetzungen (`Resources`) |
| `Inventory.Data` | EF Core/SQLite, Dienste (Scan, Pakete, Deployments, Zeitpläne …) |
| `Inventory.Remoting` | Transporte (SMB, WinRM, Simulation), Erreichbarkeit, LDAP |
| `Inventory.Runner` | Programm für den Zielrechner (net48) |
| `Inventory.Launcher` | Starter für den Admin-PC: öffnet Fernzugriffe aus `inventory://`-Links (net48) |
| `Inventory.Server` | ASP.NET Core: Blazor-Oberfläche, REST-API unter `/api`, Zeitplaner |

## Entwicklung unter WSL2

Das .NET 10 SDK liegt benutzerlokal unter `~/.dotnet` (`export PATH="$HOME/.dotnet:$PATH"`).

```bash
dotnet build && dotnet test          # baut auch den net48-Runner
dotnet run --project src/Inventory.Server --launch-profile http   # Simulation, http://localhost:5101
./scripts/run-win.sh                 # echter Windows-Prozess mit echten Transporten
```

- Unter Linux läuft der Server automatisch im **Simulationsmodus**: Transporte, Erreichbarkeit und AD liefern
  Beispieldaten. Schritte, deren Name „fail“ enthält, schlagen in der Simulation fehl.
- Echte Zugriffe (SMB, Dienststeuerung, Kerberos) gehen nur als Windows-Prozess. `run-win.sh` veröffentlicht
  nach `%LOCALAPPDATA%\InventoryDev` und startet dort; Datenbank und Paketdateien liegen damit auf NTFS.
- Umgebungsspezifisches (z. B. die erlaubte Gruppe) gehört in `scripts/local.env`, das nicht eingecheckt wird;
  `run-win.sh` liest die Datei ein. Beispiel: `Inventory__AllowedGroups__0='FIRMA\Domänen-Admins'`
- Der Server selbst taugt nicht als SMB-Testziel: lokale Zugriffe nutzen immer das Konto des Server-Prozesses.

## Installation

1. Von der [Release-Seite](https://github.com/erSitzt/inventory/releases/latest) `Inventory-Setup-x.y.z.exe` laden.
2. Auf dem Windows-Server als Administrator ausführen. Der Assistent fragt nach Port, erlaubten Windows-Gruppen und
   Dienstkonto, legt den Dienst „Inventory“ an und gibt auf Wunsch den Port in der Firewall frei.
3. Die Oberfläche unter `http://<server>:5100` öffnen – oder unter `https://<server>:5101`, siehe [HTTPS](#https).

Programmdateien liegen unter `C:\Program Files\Inventory`, Daten und Einstellungen unter `C:\ProgramData\Inventory`.
Auf dem Server muss nichts weiter installiert sein (.NET ist enthalten).

Unbeaufsichtigt:

```
Inventory-Setup-x.y.z.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /PORT=5100 /GROUPS="FIRMA\Domänen-Admins"
```

Weitere Schalter: `/SERVICEACCOUNT="FIRMA\svc-inventory" /SERVICEPASSWORD=…`, `/NOFIREWALL`, `/LOG=setup.log`.
Zu jeder Datei eines Releases steht die SHA-256-Prüfsumme in `SHA256SUMS.txt`.

### HTTPS

Der Server antwortet gleichzeitig über HTTP (`Urls`, Standardport 5100) und über HTTPS (Standardport 5101). HTTPS wird
unter *Einstellungen → HTTPS* eingerichtet; in `appsettings.json` muss dafür nichts geändert werden.

- **Zertifikat**, eines von:
  - **Selbstsigniert** (Standard): Inventory erzeugt es für die Namen des Servers (voller Name, Kurzname, `localhost`)
    und der Adressen, die für die Agenten und für HTTPS eingetragen sind, gültig für 824 Tage, und erneuert es 60 Tage
    vor dem Ablauf mit demselben Schlüssel. Browser vertrauen ihm nicht von sich aus: *Zertifikat herunterladen
    (.cer)* und per Gruppenrichtlinie unter *Vertrauenswürdige Stammzertifizierungsstellen* verteilen (Macs: ein
    Zertifikatsprofil des MDM).
  - **Zertifikatspeicher des Computers** (*Lokaler Computer → Eigene Zertifikate*, nur Windows): ein Zertifikat aus der
    Liste wählen. Inventory merkt sich seinen Namen und nimmt immer das neueste gültige Zertifikat dafür, dessen Kette
    der Server vertraut – Zertifikate Ihrer Active-Directory-Zertifizierungsstelle (Autoenrollment) und
    Let's-Encrypt-Zertifikate, die [win-acme](https://www.win-acme.com/) dort ablegt, werden ohne weiteren Schritt
    erneuert. Das Dienstkonto braucht Zugriff auf den privaten Schlüssel (Lokales System hat ihn).
  - **Datei auf dem Server:** PFX/P12 mit Passwort oder PEM (das Zertifikat und danach seine Kette; der Schlüssel in
    derselben Datei oder einer Schlüsseldatei), z. B. von certbot oder einem Skript. Wird innerhalb einer Stunde neu
    geladen, wenn sie sich ändert.
  - **Hochgeladene PFX-Datei:** verschlüsselt im Datenverzeichnis abgelegt; wird nicht erneuert.
  - **Let's Encrypt, eingebaut:** Inventory beantragt das Zertifikat selbst mit der DNS-Prüfung (dns-01) und erneuert
    es, wenn ein Drittel der Laufzeit übrig ist (bei 90 Tagen: 30 Tage vor dem Ende); eine gescheiterte Erneuerung wird
    alle 6 Stunden wiederholt und löst den Zertifikatsalarm aus. Für die Prüfung setzt Inventory kurz einen TXT-Eintrag
    `_acme-challenge.<name>` in **Azure DNS**; der Server muss also aus dem Internet nicht erreichbar sein. Die Namen
    (z. B. `inventory.example.com`, auch `*.example.com`) müssen in einer öffentlichen DNS-Zone in Azure liegen und im
    internen DNS auf den Server zeigen – die Einstellungsseite warnt, wenn nicht. *Testzertifikat* nutzt die
    Testumgebung von Let's Encrypt (ohne Vertrauen, großzügige Grenzen) – am besten zuerst damit probieren.

  Ein neues Zertifikat gilt sofort für neue Verbindungen, ohne Neustart. Ein unbrauchbares (abgelaufen, ohne privaten
  Schlüssel, nicht für Server gedacht) wird abgelehnt, das bisherige bleibt. Lässt sich das gewählte Zertifikat beim
  Start nicht laden, springt das selbstsignierte ein und die Seite sagt warum. Der Alarm *Das HTTPS-Zertifikat des
  Servers läuft bald ab oder lässt sich nicht laden* warnt 14 Tage vor dem Ende.
- **Port:** Eine Änderung startet den Dienst neu. Hat das Setup die Firewall-Regel für HTTP angelegt (`Inventory`),
  legt der Server `Inventory HTTPS` für den HTTPS-Port selbst an; nach `/NOFIREWALL` lässt er die Firewall in Ruhe. Ist
  der Port belegt, läuft Inventory ohne HTTPS und die Seite sagt es.
- **Adresse und Umleitung:** Die HTTPS-Adresse (z. B. `https://inventory.example.local:5101`) wird aus der Adresse für
  die Agenten und dem Zertifikat abgeleitet oder eingetragen. Links in Benachrichtigungen nutzen sie. *Browser von HTTP
  auf HTTPS umleiten* schickt Seitenaufrufe dorthin (beim selbstsignierten Zertifikat zunächst aus); Agenten, Skripte,
  die API, MCP und Downloads arbeiten weiter über HTTP. HSTS gibt es nicht – es gälte für alle Ports des Hosts.
- **Anmeldung:** Die Windows-Anmeldung (Kerberos) funktioniert über HTTPS mit demselben SPN (`HTTP/<server>`). Der
  HTTPS-Endpunkt spricht nur HTTP/1.1, weil Negotiate nicht über HTTP/2 geht. Microsoft Entra ID verlangt für die
  Umleitungs-URI HTTPS.
- **Azure DNS für Let's Encrypt:** Im Entra Admin Center eine App-Registrierung anlegen (*App-Registrierungen → Neue
  Registrierung*, ohne Umleitungs-URI) und unter *Zertifikate & Geheimnisse* einen geheimen Clientschlüssel erzeugen. Im
  Azure-Portal die DNS-Zone öffnen, *Zugriffssteuerung (IAM) → Rollenzuweisung hinzufügen*, Rolle **DNS Zone
  Contributor**, Mitglied: die App-Registrierung – nur auf der Zone, nicht auf dem Abonnement. Mandanten-ID, Client-ID,
  Geheimnis, Abonnement-ID, Ressourcengruppe und Zone unter *Einstellungen → HTTPS* eintragen. Das Geheimnis wird
  verschlüsselt gespeichert; der Schlüssel des ACME-Kontos bleibt im Datenverzeichnis.
- **Eine eigene Kestrel-Konfiguration** in `appsettings.json` (Abschnitt `Kestrel` oder eine `https://`-Adresse in
  `Urls`) funktioniert weiter; das eingebaute HTTPS bleibt dann aus.
- **Agenten** wechseln von selbst auf HTTPS und behalten die installierte Adresse als Rückfall (siehe [Agent](#agent)).
- **Abgeschaltet:** `Inventory:Https:Enabled = false` in `appsettings.json`, z. B. hinter einem Reverse-Proxy, der TLS
  übernimmt.

## Aktualisieren

- **In der Oberfläche:** Der Server fragt alle paar Stunden bei GitHub nach. Gibt es eine neuere Version, erscheint oben
  ein Hinweis; unter *Einstellungen → Updates* stehen die Änderungen und der Knopf „Jetzt aktualisieren“. Dort lässt sich
  auch die automatische Aktualisierung in einem nächtlichen Wartungsfenster einschalten (Standard: aus).
- **Von Hand:** das neue Setup über die vorhandene Installation ausführen. Einstellungen und Daten bleiben erhalten.

Vor jeder Aktualisierung über die Oberfläche wird die Datenbank gesichert, laufende Deployments werden abgewartet, und
das Ergebnis steht im Protokoll. Agenten aktualisieren sich danach selbst. Ein Zurück auf eine ältere Version geht nur
über die Sicherung (`backups`), weil neuere Versionen das Datenbankschema erweitern.

Die Selbstaktualisierung setzt voraus, dass der Dienst als Lokales System oder mit lokalen Administratorrechten läuft.
Abschalten lässt sich die Update-Prüfung mit `Inventory:Update:Enabled = false`.

> **Zur Vertrauenskette:** Über Updates gelangt neuer Programmcode auf den Server und über die Agenten auf alle
> verwalteten Rechner. Releases werden mit einem eigenen, selbstsignierten Zertifikat des Projekts signiert,
> sobald eines unter `installer/signing` eingecheckt ist; sein öffentlicher Teil wird dann mit jeder Version
> ausgeliefert. Eine solche Version spielt nur ein Setup ein, dessen Signatur unversehrt ist und von einem der Zertifikate der *installierten* Version
> stammt – eine veränderte oder anders signierte Datei wird verworfen. *Einstellungen → Updates* zeigt, ob die eigene
> Version Signaturen prüft; eine ohne Zertifikat gebaute Version (von vor dem Zertifikat oder aus einem Fork) prüft
> nur die Prüfsumme, und die sichert die Übertragung, nicht die Herkunft.
>
> Selbstsigniert heißt: die Signatur belegt, dass ein Update vom selben Schlüssel stammt wie die bereits laufende
> Version, nicht, wer dahintersteht. Windows, SmartScreen und Endpunktschutz vertrauen dem Zertifikat von sich aus
> nicht. Wer das möchte, verteilt die `.cer`-Datei per Gruppenrichtlinie in *Vertrauenswürdige
> Stammzertifizierungsstellen* und *Vertrauenswürdige Herausgeber* der eigenen Rechner – erst nach der Entscheidung,
> den Releases zu vertrauen.
>
> `Inventory:Update:TrustedThumbprints` ergänzt Zertifikate (eigene Builds), `Inventory:Update:RequiredPublisher`
> lässt zusätzlich einen Herausgeber zu, dem Windows vertraut, `Inventory:Update:AllowUnsigned` schaltet die Prüfung ab.

### Release erstellen (für Maintainer)

Ein Tag `vX.Y.Z` startet die Pipeline (`.github/workflows/release.yml`): Tests, Veröffentlichung, Setup, ZIP,
Prüfsummen, GitHub-Release mit automatisch erzeugten Notizen. Tags mit Zusatz (`v1.2.0-rc1`) werden als Vorabversion
markiert und von der Update-Prüfung ignoriert.

Signatur: `scripts/new-signing-cert.sh --set-secrets` erzeugt ein selbstsigniertes Code-Signing-Zertifikat, hinterlegt
es als Secrets `SIGNING_CERT_PFX` (Base64 der PFX-Datei) und `SIGNING_CERT_PASSWORD` und schreibt das öffentliche
Zertifikat nach `installer/signing/`; dieses wird eingecheckt. Die Pipeline signiert dann Server, Runner, Starter und
Setup und verweigert ein Release, dessen Signaturzertifikat nicht unter den eingecheckten ist – Server könnten es
nicht einspielen. Für einen Zertifikatswechsel das neue dazulegen und das alte noch ein Release lang behalten (siehe
`installer/signing/README.md`).

### Einstellungsseite

Die *Einstellungen* sind in Bereiche und vier Gruppen geteilt: *Betrieb* (Scannen und Erreichbarkeit,
Softwareverteilung, Agenten), *Sicherheit* (Endpoint-Schutz, Anmeldung und Rollen, HTTPS), *Anbindungen* (Active
Directory, Virtualisierung, KI-Assistenten, Plugins) sowie *Server und Daten* (Updates, Berichte, Daten und
Aufbewahrung, Export und Import). Die Liste links zeigt zu jedem Bereich in einer Zeile den aktuellen Stand, etwa wie oft
der Heartbeat läuft; jeder Bereich hat eine eigene Adresse (`/settings/agents`), Links und Benachrichtigungen führen
direkt dorthin. Das Suchfeld über der Liste findet eine einzelne Einstellung über ihren Namen, ihren Hilfetext oder
Begriffe wie *VPN* oder *Passphrase*.

Änderungen werden gesammelt statt Feld für Feld gespeichert: Eine Leiste am unteren Rand zählt sie, nennt die Bereiche,
in denen sie liegen, und speichert oder verwirft alle auf einmal; eine geänderte Zeile trägt die Marke *geändert*. Eine
Einstellung, die nur zählt, wenn eine andere eingeschaltet ist, steht eingerückt darunter und ist bis dahin ausgegraut.
Wer die Seite mit ungespeicherten Änderungen verlässt, wird vorher gefragt. Knöpfe, die sofort etwas tun – *Jetzt
prüfen*, *Jetzt synchronisieren*, *Geheimnis erneuern*, das Hochladen des Logos, die Download-Seite und *Jetzt
aktualisieren* – wirken weiterhin sofort.

### Konfiguration (`C:\ProgramData\Inventory\appsettings.json`)

| Schlüssel | Bedeutung |
|---|---|
| `Urls` | HTTP-Adressen der Weboberfläche, z. B. `http://*:5100`; HTTPS wird in der Oberfläche eingerichtet (siehe [HTTPS](#https)) |
| `Inventory:DataDirectory` | Datenbank, Schlüssel, Paketdateien (`repository`), Fotos (`photos`), Sicherungen (`backups`) |
| `Inventory:Language` | Standardsprache der Oberfläche und der Hintergrundläufe (`en` oder `de`); Benutzer schalten in der Kopfleiste um |
| `Inventory:Authentication` | `Windows` (Standard auf Windows), `Oidc`, beides (`Windows,Oidc`) oder `None` |
| `Inventory:AllowedGroups` | Windows-Gruppen der **Administratoren**, als Name (`FIRMA\IT-Admins`) oder SID. Standard: lokale Administratoren (`S-1-5-32-544`) |
| `Inventory:Roles:Admin`, `Operator`, `Viewer` | Windows-Gruppen je Rolle (siehe [Rollen](#rollen)); `Roles:Admin` ergänzt `AllowedGroups` |
| `Inventory:Oidc:TenantId` | Entra-Mandant (GUID oder Domäne); für andere Anbieter stattdessen `Inventory:Oidc:Authority` |
| `Inventory:Oidc:ClientId`, `ClientSecret` | Aus der App-Registrierung |
| `Inventory:Oidc:AllowedGroups` | Objekt-IDs der Administratorgruppen oder Namen von App-Rollen |
| `Inventory:Oidc:Roles:Admin`, `Operator`, `Viewer` | Gruppen oder App-Rollen je Rolle; ohne jeden Eintrag hier oder in `AllowedGroups` startet der Server nicht |
| `Inventory:Update:Enabled`, `Repository`, `RequiredPublisher`, `TrustedThumbprints`, `AllowUnsigned` | Update-Prüfung, Quelle der Releases, erwarteter Herausgeber der Signatur |
| `Inventory:Catalog:Url` | Adresse oder Pfad der `catalog.json` der Paketbibliothek |
| `Inventory:Catalog:VersionsUrl` | Ordner mit den Versionslisten (`<winget-ID>.json`); leer = nur die aktuelle Version anbieten |
| `Inventory:Catalog:IndexUrl` | Adresse oder Pfad des Suchindex `winget.json`; leer = Suche in ganz winget abschalten |
| `Inventory:Https:Enabled` | `false` = kein eingebautes HTTPS (z. B. hinter einem Reverse-Proxy); Standard an, siehe [HTTPS](#https) |
| `Inventory:Https:AcmeDirectory` | ACME-Verzeichnis einer anderen Zertifizierungsstelle statt Let's Encrypt (z. B. einer internen ACME-CA) |
| `Inventory:Simulate` | `true` = keine echten Zugriffe |

### Anmeldung

Windows-Anmeldung und OIDC lassen sich einzeln oder gemeinsam aktivieren. Sind beide aktiv, erscheint eine Auswahlseite;
beide Wege führen zur selben Sitzung. Die Agenten-Schnittstelle ist davon unabhängig (eigene Schlüssel).

#### Rollen

Jede Anmeldung bekommt die höchste Rolle, die ihre Gruppen hergeben; ein Konto ohne Rolle wird abgewiesen.

Das sind die Standardwerte; ein Administrator kann sie je Funktion unter *Berechtigungen* ändern (siehe unten).

| Rolle | Darf |
|---|---|
| **Betrachter** (Viewer) | alles ansehen: Rechner, Software, Änderungen, Deployments, Pakete, Sammlungen, Zeitpläne, Berichte |
| **Operator** | zusätzlich scannen und Erreichbarkeit prüfen, freigegebene Pakete verteilen, Deployments abbrechen und wiederholen, Fernzugriff nutzen, das Protokoll lesen |
| **Administrator** | alles Übrige: Pakete anlegen und ändern (sie laufen als Lokales System auf jedem Rechner), Paketbibliothek, Deinstallation, Fernbefehle, Sammlungen, Zeitpläne, Rechner, Zugangsdaten, API-Tokens, Einstellungen |

Die Gruppen werden je Anmeldeweg eingetragen (`Inventory:Roles:…` für Windows, `Inventory:Oidc:Roles:…` für OIDC). Die
bisherigen Einstellungen `AllowedGroups` gelten weiter als Administratoren; eine Installation ohne `Roles` verhält sich
also wie bisher. API-Tokens tragen eine eigene Rolle, die beim Anlegen gewählt wird; Tokens aus der Zeit vor den
Rollen sind Administrator-Tokens. Für Oberfläche und API gelten dieselben Regeln: ohne die Rolle werden Schaltflächen
nicht angeboten, und API-Aufrufe antworten mit `403`.

```json
"Inventory": {
  "AllowedGroups": [ "FIRMA\\IT-Admins" ],
  "Roles": { "Operator": [ "FIRMA\\Helpdesk" ], "Viewer": [ "FIRMA\\IT-Audit" ] }
}
```

**Berechtigungen.** Unter *Berechtigungen* legt ein Administrator die Mindestrolle je Funktion und Weg fest –
Weboberfläche, REST-API und MCP (KI-Assistenten) – oder schaltet einen Weg für alle ab („Aus“). Beispiel: Betrachter-Tokens
dürfen Ereignisprotokolle per MCP lesen, die API bleibt bei Operatoren. „Alle Wege“ setzt eine ganze Zeile auf einmal,
eine Vorschau zeigt, was ein Betrachter, Operator oder Administrator dann darf und welche MCP-Werkzeuge ein solches Token
bekommt, und jede Änderung landet als `Permissions changed` im Protokoll. API und MCP übernehmen eine Änderung sofort,
geöffnete Seiten anderer Benutzer nach dem Neuladen. Einige Felder bleiben fest und zeigen ein Schloss mit dem Grund:
KI-Assistenten bekommen nie Remote-Befehle, freie Protokollpfade oder das Freigeben von Paketen; Felder ohne
MCP-Werkzeug oder API-Aufruf sind aus; Inventar lesen in der Weboberfläche ist die Grundlage jeder Rolle. Zugangsdaten,
API-Tokens, Einstellungen, Benachrichtigungen, Plugins, Paketbibliothek, Agent-Setup, Datenexport und die Berechtigungen
selbst bleiben immer bei den Administratoren, ebenso gespeicherte Zugangsdaten für einen Rechner, einen Remote-Befehl
oder einen Paketschritt auswählen oder einen Schritt als sie ausführen: Wer unterhalb von Admin Remote-Befehle ausführen
oder Pakete bearbeiten darf, nutzt die am Rechner eingestellten Zugangsdaten und kann Schritte, die als gespeicherte
Zugangsdaten laufen, nicht ändern. Plugin-Aktionen behalten die Rolle, die ihr Plugin festlegt. Die
Standardwerte entsprechen dem Verhalten früherer Versionen; *Alle auf Standard* stellt sie wieder her.

![Berechtigungen](docs/screenshots/de/permissions.png)

**Operator-Bereiche.** Operatoren und Betrachter lassen sich auf die Rechner bestimmter Sammlungen beschränken („darf nur
Standort B“): `Inventory:OperatorScopes` nennt Gruppen (Windows-Gruppen bzw. bei OIDC Gruppen-IDs oder App-Rollen) und
die Sammlungen, auf denen deren Mitglieder handeln dürfen. Solche Benutzer *sehen* weiterhin alles, aber was sie auf
Rechnern tun dürfen – Scannen, Wecken, Bereitstellen, Abbrechen, Wiederholen, Fernzugriff und was *Berechtigungen* ihnen
darüber hinaus erlaubt – geht nur auf Rechnern, die gerade Mitglied dieser Sammlungen sind – dynamische Sammlungen zählen so, wie sie in dem Moment sind. Mehrere passende Einträge addieren sich; ein Benutzer
ohne passenden Eintrag ist nicht beschränkt, Administratoren sind es nie. Rechner bearbeiten und Sammlungen bearbeiten gibt
es mit Operator-Bereich nie, gleich was unter *Berechtigungen* steht: Sammlungen legen den Bereich fest, und ein geänderter
Name oder eine geänderte Verbindungsadresse könnte einen Rechner im Bereich auf einen beliebigen anderen umlenken. Ein Sammlungsname, den es nicht gibt, gibt
nichts frei. Die Bereiche werden bei der Anmeldung gelesen, eine Änderung gilt also ab der nächsten Anmeldung.
API-Tokens sind nicht beschränkt (nur Administratoren legen sie an). Fernzugriff startet vom PC des Operators mit dessen
eigenen Windows-Rechten; der Bereich bestimmt nur, was Inventory anbietet.

```json
"Inventory": {
  "Roles": { "Operator": [ "FIRMA\\Helpdesk" ] },
  "OperatorScopes": [
    { "Groups": [ "FIRMA\\Helpdesk-StandortB" ], "Collections": [ "Standort B" ] },
    { "Groups": [ "FIRMA\\Aussendienst" ], "Collections": [ "Notebooks" ] }
  ]
}
```

**Microsoft Entra ID einrichten**

1. Im Entra Admin Center unter *App-Registrierungen* eine neue Registrierung anlegen, Plattform **Web**, Umleitungs-URI
   `https://<server>:<port>/signin-oidc`. Entra akzeptiert nur HTTPS (Ausnahme: `http://localhost`).
2. Unter *Zertifikate & Geheimnisse* einen geheimen Clientschlüssel erzeugen.
3. Berechtigung in das Token bringen – eine der beiden Varianten:
   - *Tokenkonfiguration → Gruppenanspruch hinzufügen → Sicherheitsgruppen* (ID-Token, Gruppen-ID). In
     `Inventory:Oidc:AllowedGroups` kommen dann die **Objekt-IDs** der Gruppen. Bei Benutzern mit mehr als 200 Gruppen
     lässt Entra den Anspruch weg; dann die zweite Variante nehmen.
   - *App-Rollen* anlegen und Benutzern oder Gruppen zuweisen (Unternehmensanwendung → Benutzer und Gruppen). In
     `AllowedGroups` kommt der **Wert** der Rolle.
4. Konfiguration ergänzen (das Geheimnis gehört nicht ins Repository, sondern in `C:\ProgramData\Inventory\appsettings.json`
   auf dem Server bzw. für die Entwicklung in `scripts/local.env`):

```json
{
  "Inventory": {
    "Authentication": "Windows,Oidc",
    "Oidc": {
      "TenantId": "<Mandanten-ID>",
      "ClientId": "<Anwendungs-ID>",
      "ClientSecret": "<Geheimnis>",
      "AllowedGroups": [ "<Objekt-ID der Gruppe oder Name der App-Rolle>" ]
    }
  }
}
```

HTTPS wird unter *Einstellungen → HTTPS* eingerichtet (siehe [HTTPS](#https)). Ein eigener Abschnitt `Kestrel` in
`appsettings.json` funktioniert weiter und schaltet das eingebaute HTTPS ab.

**API-Tokens** für Skripte werden in der Oberfläche unter *API-Tokens* angelegt und funktionieren in jedem Anmeldemodus:

```bash
curl -H "Authorization: Bearer inv_…" https://<server>:<port>/api/computers
```

Mit aktiver Windows-Anmeldung geht weiterhin auch `curl --negotiate -u : …`.

### Benachrichtigungen

Unter *Benachrichtigungen* richten Administratoren die Kanäle ein, über die der Server Nachrichten verschickt.

| Kanal | Einstellungen |
|---|---|
| E-Mail | Mailserver und Port, Verschlüsselung (STARTTLS auf 587, SSL/TLS auf 465 oder keine für ein Relay im eigenen Netz auf 25), auf Wunsch Anmeldung mit gespeicherten Zugangsdaten, Absenderadresse und Empfänger (mehrere, durch Komma oder Zeilenumbruch getrennt). *Aussehen*: *gestaltet* (HTML mit Textteil für Programme ohne HTML: Kopfleiste mit Logo und Dringlichkeit, betroffene Rechner als Tabelle mit Links, Knöpfe zu Inventory und zur Regel) oder *nur Text*. Als Logo dient das Firmenlogo aus *Einstellungen → Berichte*, sonst das von Inventory; es reist in der Nachricht mit, Mailprogramme zeigen es also ohne Nachladen. Der Betreff beginnt mit `[Inventory]` und dem Namen der Alarmregel. |
| Webhook | Adresse und Format: *Microsoft Teams* (eine Adaptive Card für einen per Teams-Workflow angelegten Webhook: farbiger Kopf, Angaben, eine Zeile je betroffenem Rechner – bis zu zehn, danach die Anzahl – und Knöpfe; ohne Bilder, weil Teams sie aus der Cloud lädt und einen internen Server nicht erreicht), *Slack* (Blöcke, auch von kompatiblen Diensten verstanden) oder *Allgemein* – ein JSON-Objekt `{"source":"Inventory","title":…,"text":…,"severity":"info"\|"warning"\|"error"\|"resolved","link":…,"timeUtc":…,"rule":…,"facts":[{"label","value"}],"items":[{"name","link","detail","value","level"}],"more":…,"note":…}`; `title` trägt wie bisher den Regelnamen vorn. |

Eine Webhook-Adresse enthält meist das Geheimnis, das das Schreiben erlaubt; sie wird deshalb wie Passwörter
verschlüsselt gespeichert und nie wieder angezeigt, und Fehlermeldungen wiederholen sie nicht. *Test senden* schickt
eine Probenachricht über einen Kanal, auch über einen abgeschalteten. Je Kanal steht das Ergebnis des letzten Versands.

**Alarmregeln** auf derselben Seite legen fest, was gemeldet wird:

| Auslöser | Meldet |
|---|---|
| Ein Rechner kommt in eine Sammlung | die Rechner, die seit der letzten Prüfung neu in der Sammlung sind. Dynamische Sammlungen sind die Regelsprache: „Virenschutz aus“, „seit 60 Tagen nicht im AD gesehen“ oder „Platte fast voll“ sind Sammlungen, die Regel meldet, wer hineinkommt. |
| Eine Sammlung erreicht eine Mitgliederzahl / Scan-Fehler erreichen eine Anzahl Rechner | einmal, wenn die Zahl die Schwelle erreicht, und erst wieder, nachdem sie darunter gefallen war. |
| Eine Verteilung endet mit Fehlern | jede abgeschlossene Verteilung mit fehlgeschlagenen Rechnern, mit Link dorthin. |
| Eine Lizenz ist überschritten | eine Lizenz, für die mehr Installationen gefunden als Lizenzen erfasst sind, einmal beim Eintreten. |
| Ein Rechner kommt hinzu | neue Rechner, gleich auf welchem Weg (von Hand, Import, Verzeichnisabgleich, Agent). |
| Ein neues Gerät erscheint im Netz | Adressen, die der Gerätescan zum ersten Mal findet. |
| Eine Verteilung wartet auf Freigabe | ein KI-Assistent möchte ein noch nicht freigegebenes Paket verteilen. |
| Das HTTPS-Zertifikat des Servers läuft bald ab oder lässt sich nicht laden | höchstens einmal am Tag, ab 14 Tagen vor Ablauf. |
| Ein Zeitplan schlägt fehl oder wird verpasst, der Active-Directory-Abgleich, die Datenbanksicherung, die Server-Aktualisierung oder ein Plugin-Auftrag schlägt fehl | den Fehler mit seinem Grund. |

Außer bei Prüfungen (unten) werden nur Veränderungen gemeldet: was beim Anlegen einer Regel schon zutrifft, ist ihr Ausgangsstand, und frühere
Verteilungen werden nicht nachgemeldet. Sammlungen und Bestand werden alle fünf Minuten geprüft, Fehler von Diensten
binnen einer Minute gemeldet. *Pause nach einer Nachricht* hält eine Regel eine Weile still; was in der Pause
geschieht, wird nicht nachgereicht. Nimmt kein Kanal eine Nachricht an (Mailserver nicht erreichbar), geht nichts
verloren: die Regel findet die Veränderung bei der nächsten Prüfung wieder, und Fehler von Diensten werden etwa zehn
Minuten lang erneut versucht. Eine Regel schickt an alle eingeschalteten Kanäle oder an die gewählten. Links in
Nachrichten verwenden die HTTPS-Adresse des Servers, ohne HTTPS die Adresse aus *Einstellungen → Agenten*.

**Prüfungen** sind Alarmregeln, die sich jeden Rechner oder das Netzwerk ansehen und das Gefundene als offene Probleme führen:

| Prüfung | Findet | Vorgabe |
|---|---|---|
| Ein Laufwerk ist fast voll | feste Laufwerke mit weniger freiem Platz als beide Grenzen; so wird ein großes Laufwerk mit wenig Prozent, aber reichlich Platz nicht gemeldet. Auf Wunsch nur das Systemlaufwerk (C:, beim Mac /). Rot unter der Hälfte der Prozent oder einem Viertel der Gigabyte. | 10 % und 20 GB |
| Ein Datenträger meldet einen Fehler | physische Datenträger, die das System als *Warnung* oder *Fehlerhaft* meldet. | – |
| Virenschutz ist aus oder veraltet | kein aktiver Echtzeitschutz (weder Defender noch ein anderes registriertes Produkt) oder veraltete Definitionen. | – |
| Die Firewall ist aus | ein Profil der Windows-Firewall (Domäne, privat, öffentlich) oder die Mac-Firewall ausgeschaltet. | – |
| Das Systemlaufwerk ist nicht verschlüsselt | BitLocker bzw. FileVault auf dem Systemlaufwerk aus. | – |
| Sicherheitsupdates stehen zu lange aus | Sicherheitsupdates warten, und seit den angegebenen Tagen wurde nichts installiert. | 14 Tage |
| Ein Neustart steht zu lange aus | ein Neustart ist nötig, um Updates abzuschließen, und der Rechner läuft seit den angegebenen Tagen. | 7 Tage |
| Ein Rechner wurde länger nicht gesehen | seit den angegebenen Tagen weder an der Domäne angemeldet noch vom Inventory gesehen. | 14 Tage |
| Der letzte Scan ist zu alt | seit den angegebenen Tagen kein Scan, oder nie gescannt. | 7 Tage |
| Ein Akku ist verschlissen | Akkukapazität unter dem angegebenen Anteil der ursprünglichen. | 60 % |
| Eine Garantie läuft bald ab | die Garantie endet innerhalb der angegebenen Tage oder ist abgelaufen. | 30 Tage |
| Ein automatischer Dienst läuft nicht | Dienste auf *Automatisch*, die beendet sind; rot, wenn der Dienst mit einem Fehler endete. Ohne eigene Liste bleiben Dienste mit verzögertem oder Trigger-Start und Dienste, die ohne Fehler beendet wurden, außen vor; Agenten vor dieser Version liefern diese Angaben nicht, für sie gelten nur die Ausnahmen. Namen und Anzeigenamen, `*` als Platzhalter. | alle automatischen Dienste außer gupdate, gupdatem, edgeupdate, edgeupdatem, sppsvc, MapsBroker, RemoteRegistry, tiledatamodelsvc, WbioSrvc |
| Ein Netzwerkgerät ist nicht erreichbar | Geräte der gewählten Arten, die der letzte Geräte-Scan ihres Bereichs nicht mehr gefunden hat und die seit den angegebenen Stunden nicht gesehen wurden; Bereiche ohne Scan-Zeitplan melden nichts. | 2 Stunden; Switches, Router, Firewalls, Access Points, Speicher, Drucker, Hypervisoren, USV |
| Verbrauchsmaterial eines Druckers geht zur Neige | Toner, Tinte und anderes Material unter dem angegebenen Prozentsatz; rot, wenn leer. | 10 % |
| Ein Subnetz ist fast voll | Subnetze unter *IP-Adressen* mit weniger freien Adressen als beide Grenzen; rot, wenn keine mehr frei ist, unter der Hälfte des Prozentsatzes oder unter einem Viertel der Adressen. | 10 % und 10 Adressen |
| Ein Host der Virtualisierung ist nicht verbunden | Hosts, die die Verwaltung der Virtualisierung als nicht verbunden meldet. | – |

Eine Prüfung von Rechnern gilt für alle Rechner oder für die Mitglieder einer Sammlung. Jedes Problem wird einmal gemeldet – mehrere
in einer Nachricht, eine Zeile je Laufwerk bzw. Rechner – und bleibt offen, bis die Prüfung es nicht mehr findet; dann
meldet die Regel es als behoben, wenn das nicht abgeschaltet ist. Eine Erinnerung an noch offene Probleme kann täglich
oder wöchentlich kommen. Beim Start meldet eine Regel die schon bestehenden Probleme oder nimmt sie als Ausgangsstand.
Verlässt ein Rechner die Sammlung, wird er gelöscht oder ändern sich Auslöser oder Grenzen der Regel, schließen seine
Probleme ohne Nachricht; Probleme, die nie zugestellt wurden, ebenso. Der Reiter *Offene Probleme* listet, was die
Prüfungen gerade finden, nach Regel filterbar; quittieren muss man nichts. Beim Bearbeiten zeigt der Dialog, was die
Prüfung jetzt finden würde, und *Vorschau senden* schickt diese Nachricht mit echten Daten an die gewählten Kanäle.

Statt sofort kann eine Prüfung einmal am Tag zu einer gewählten Stunde (Serverzeit) melden. Alle Tagesregeln mit
gleicher Stunde und gleichen Kanälen teilen sich eine Sammelmail, *Was heute Aufmerksamkeit braucht*: eine Zeile je
Regel mit ihren offenen Problemen, was seit der letzten Sammelmail neu und behoben ist, und einem Link zu den Problemen.
Ist der Server zu der Stunde aus, kommt die Sammelmail beim nächsten Durchlauf; nimmt sie kein Kanal an, kommt sie
erneut.

Prüfungen lesen, was der letzte Scan geliefert hat; sie beobachten die Rechner nicht selbst. Ein volllaufendes
Laufwerk fällt nach dem nächsten Scan des Rechners auf, ein Scan-Zeitplan (etwa täglich) hält die Prüfungen also
aussagekräftig. Nachrichten nennen das Alter der Daten, und die Vorschau weist auf Rechner hin, die seit einer Woche
nicht gescannt wurden. Die Prüfungen im Netzwerk hängen ebenso vom Geräte-Scan der Bereiche, von *IP-Adressen* und von
der Synchronisierung der Virtualisierungs-Hosts ab.

Der Server braucht eine ausgehende Verbindung zum Mailserver bzw. zum Webhook-Dienst. Webhooks nutzen den Proxy aus
den Systemeinstellungen des Dienstkontos; E-Mail geht direkt.

### Berichte

Ein Bericht ist eine gespeicherte Liste. Administratoren richten ihn unter *Berichte* ein; öffnen kann ihn jeder, der
die Oberfläche nutzen darf.

| Einstellung | Bedeutung |
|---|---|
| Quelle | *Rechner* (eine Zeile je Rechner, rund 60 Spalten aus Inventar, Sicherheit, Verzeichnis und Bestandsdaten), *Installierte Software* und *Ausstehende Updates* (eine Zeile je Rechner und Eintrag), *Verteilungen* (je eine Zeile mit den Zahlen erfolgreicher, fehlgeschlagener, abgebrochener und offener Rechner) oder *Änderungen* (der Verlauf des Inventars) |
| Sammlung | beschränkt die Zeilen auf die Rechner einer Sammlung – dynamische Sammlungen werden bei jedem Lauf des Berichts ausgewertet |
| Zeitraum | bei Verteilungen und Änderungen: die Zahl der Tage zurück (Standard 30) |
| Spalten und Sortierung | welche Spalten erscheinen und nach welcher sortiert wird. Zahlen werden als Zahlen sortiert; leere Werte stehen am Ende. |

Jeder Bericht lässt sich im Browser öffnen und in drei Formaten herunterladen, auch über die API
(`/api/reports/saved`). Ein Bericht liefert höchstens 100.000 Zeilen.

| Format | |
|---|---|
| CSV | Semikolon-getrennt, UTF-8 mit BOM |
| Excel | ein Blatt mit fixierter, filterbarer Kopfzeile; Zahlenspalten sind Zahlen, alles andere Text, sodass nie etwas als Formel ausgewertet wird |
| PDF | A4 quer: Kopf mit Titel, Quelle, Stand und – falls unter *Einstellungen → Berichte* hinterlegt – Name und Logo der Organisation; die Beschreibung über der Tabelle; die farbige Kopfzeile auf jeder Seite; Seitenzahlen im Fuß. Lange Werte brechen auf bis zu drei Zeilen um, erst dann werden sie gekürzt. Eine Tabelle, die nicht auf eine Seite passt, macht zuerst ihre breitesten Spalten schmaler und läuft dann auf weiteren Seiten weiter, jeweils mit der ersten Spalte davor. Höchstens 5.000 Zeilen – für längere Listen Excel nehmen. Zeichen außerhalb des westeuropäischen Zeichenvorrats erscheinen als `?`. |

**Beispiele:** beim ersten Start legt der Server elf Berichte namens „Beispiel: …“ an: Hardware-Übersicht,
Sicherheitsstatus, Patch-Stand, Bestandsliste, Betriebssysteme, Windows-11-Voraussetzungen, installierte Software,
ausstehende Updates, Verteilungen der letzten 30 Tage, Änderungen der letzten 7 Tage und *möglicherweise außer Betrieb*.
Letzterer listet die Rechner, die vermutlich außer Betrieb sind oder nicht mehr im AD stehen, die am längsten stillen
zuerst, mit letzter AD-Anmeldung, letzter Sichtung durch das Inventory und OU; er filtert über die dynamische Sammlung
„Beispiel: Möglicherweise außer Betrieb“, die mit ihm entsteht. Bestehende Installationen bekommen diesen Bericht mit dem
Update einmalig dazu. Unverändert verwenden oder
einen *Duplizieren* und die Kopie anpassen. Gelöschte Beispiele kommen nicht wieder. Ihre Namen folgen der Sprache
des Servers (`Inventory:Language`).

**Per E-Mail nach Zeitplan:** ein Zeitplan mit der Aktion *Bericht versenden* führt den Bericht täglich, wöchentlich,
monatlich oder in Abständen aus und verschickt ihn über einen Benachrichtigungskanal oder alle eingeschalteten.
E-Mail-Kanäle bekommen ihn als Anhang im gewählten Format (Excel, PDF oder CSV), Webhooks einen Hinweis mit der Zeilenzahl und einem Link. Nimmt
kein Kanal ihn an, steht der Grund am Zeitplan, und eine Alarmregel für fehlgeschlagene Zeitpläne meldet ihn. Mit
einem Bericht oder einem Kanal werden auch die Zeitpläne gelöscht, die darüber verschicken.

### Protokoll

Jeder Eintrag hält den Benutzer, dessen Rolle zu diesem Zeitpunkt und die Herkunft fest (Weboberfläche, API, API-Token,
Agent oder Server). Anmeldungen, Abmeldungen und abgelehnte Anmeldungen stehen ebenfalls im Protokoll. Die direkte
Windows-Anmeldung authentifiziert jede Verbindung neu; sie erzeugt deshalb je Benutzer einen Eintrag alle zehn Stunden
statt einen pro Anfrage. Anfragen mit unbekanntem API-Token landen nicht im Protokoll, sondern im Server-Log.

Einträge bleiben standardmäßig 730 Tage erhalten; die Frist steht unter *Einstellungen* (0 behält alles). Die Seite
filtert nach Benutzer, Aktion, Zeitraum und Text und exportiert das Ergebnis als CSV – der Export selbst wird
protokolliert.

### API

Die REST-Schnittstelle ist unter `/api/docs` dokumentiert (interaktiv, mit Beispielaufrufen für curl und andere
Clients); die OpenAPI-Beschreibung liegt unter `/api/openapi.json` und lässt sich in Postman, PowerShell oder
Code-Generatoren einlesen. Beide Adressen verlangen dieselbe Anmeldung wie die übrige API.

Fehler kommen als Problem Details (`application/problem+json`) mit Statuscode zurück, nie als HTML-Seite; das gilt
auch für `/mcp`. Ein vorübergehender Fehler (der Server startet neu, die Datenbank ist belegt) ist ein 503 mit
`Retry-After`, ein unerwarteter ein 500 mit einer `requestId`, über die sich der Eintrag im Protokoll des Servers findet.

| Bereich | Endpunkte |
|---|---|
| Suche | die globale Suche über alle Arten (`GET /api/search?q=…&types=computer,subnet`) |
| Rechner | auflisten, auch gefiltert wie die Suche der Rechnerliste (`GET /api/computers?search=10.0.1.*`), anlegen, abfragen, löschen, Erreichbarkeit prüfen, wecken (Wake-on-LAN), Inventar-Scan, installierte Software, Hardware-Details, RDP-Datei, Befehl oder PowerShell-Skript ausführen, Ereignisprotokolle lesen (`POST /api/computers/<id>/events`) |
| Pakete | auflisten, anlegen, ändern, löschen; Schritte hinzufügen, ändern, verschieben und löschen; Dateien hochladen und löschen (`curl -T setup.msi …/api/packages/<id>/files/setup.msi`); Erkennung festlegen (`detection`, `verifyAfterInstall`) und Name, Version und Produktcode einer hochgeladenen MSI lesen (`…/api/packages/<id>/msi/setup.msi`) |
| Deployments | starten (auch mit Pilotgruppe), auflisten, Fortschritt je Rechner abfragen, abbrechen, die auf die Pilotgruppe wartenden Rechner freigeben |
| Protokolldateien | Protokollquellen: auflisten (alle), anlegen, ändern, zurücksetzen, löschen, auf einem Rechner testen (Administratoren); Dateien aus Quellen auflisten, lesen und durchsuchen (alle Rollen), freie Pfade nur für Administratoren |
| Sammlungen | auflisten, anlegen, ändern, löschen; Mitglieder statischer Sammlungen hinzufügen und entfernen; übergeordnete Sammlung für die Baumansicht (`parentId`; verschieben mit `PUT /api/collections/<id>/parent`, `null` = oberste Ebene); Wartungsfenster je Sammlung (`maintenanceWindow`) und das Standardfenster (`/api/settings/maintenance-window`) |
| Zeitpläne | auflisten, anlegen, ändern, löschen, sofort ausführen |
| API-Tokens | auflisten, mit einer Rolle anlegen (das Geheimnis wird einmal gezeigt), löschen – nur Administratoren |
| Zugangsdaten | auflisten (nie mit Passwort), anlegen, ändern (z. B. das Passwort wechseln), als Standard setzen, löschen – nur Administratoren |
| IP-Adressen | Subnetze mit dem Zustand jeder Adresse, freie Adressen suchen (per Ping nachgeprüft), reservieren und freigeben – Reservieren für Operatoren und Administratoren |
| Berichte | Rechner und Software als CSV oder JSON |
| Protokoll | Einträge als JSON (`/api/audit`) oder CSV (`/api/audit/export.csv`), gefiltert nach Benutzer, Aktion, Zeitraum und Text – Operatoren und Administratoren |
| MCP | `/mcp` für KI-Assistenten, siehe [KI-Assistenten (MCP)](#ki-assistenten-mcp) |
| Plugins | installierte Plugins (Administratoren), Aktionen der Plugins: auflisten und ausführen |

Das Protokoll zwischen Agent und Server (`/api/agent/…`) ist nicht Teil der dokumentierten API.

**Sicherung und Aufräumen.** Einmal täglich schreibt der Server eine konsistente Kopie der Datenbank nach `backups`
und daneben die Schlüssel als `…-keys.zip` – ohne sie sind die gespeicherten Passwörter einer Sicherung nicht lesbar;
14 Stände bleiben erhalten. Unter Windows sind die Schlüssel an den Server gebunden (DPAPI), sie lassen sich also auf
demselben Rechner zurückspielen. Paketdateien (`repository`) und Fotos (`photos`) sind nicht Teil der Sicherung: Diese
Ordner gehören in die Sicherung des Servers, vor allem die Fotos, die sich nicht erneut herunterladen lassen. Für eine Sicherung, die sich auch auf einem anderen Rechner
zurückspielen lässt, dient der [Export](#umzug-auf-einen-anderen-server-export-und-import).

Nach der Sicherung entfernt der Server, was seine Aufbewahrungsfrist überschritten hat – Protokolleinträge und
abgeschlossene Deployments (*Einstellungen*, Vorgabe je 730 Tage, 0 = alles behalten), Inventaränderungen nach zwei
Jahren – und räumt die Datenbank auf; ist ein großer Teil der Datei frei geworden, wird sie neu geschrieben, sobald
kein Deployment läuft. Deployments von Pflicht-Zeitplänen bleiben, weil der Zeitplan an ihnen erkennt, wo das Paket
schon ist.

### KI-Assistenten (MCP)

Inventory hat einen eingebauten [MCP](https://modelcontextprotocol.io)-Server: KI-Assistenten wie Claude (Claude Code,
Claude Desktop), GitHub Copilot in VS Code oder andere MCP-Clients arbeiten damit direkt mit dem Inventar. Zum
Beispiel: „Welchen Servern fehlen Sicherheitsupdates?“, „Wer hat noch Java 8?“, „Gib mir drei zusammenhängende freie
IPs in Servers und reserviere sie für den neuen SQL-Cluster“, „Scanne PC-0815“ oder „Welche Fehler hat Deployment 39 in den
Ereignisprotokollen hinterlassen?“.

Ein Administrator schaltet ihn unter *Einstellungen → KI-Assistenten (MCP)* ein; bis dahin ist er aus. Die Adresse ist
`https://<server>/mcp` (Streamable HTTP). Clients melden sich mit einem [API-Token](#api) an
(`Authorization: Bearer inv_…`), und dessen Rolle bestimmt, was der Assistent darf (standardmäßig wie unten; *Berechtigungen* ändert das je Werkzeuggruppe, siehe [Rollen](#rollen)):

| Rolle | Werkzeuge |
|---|---|
| Betrachter | Rechner suchen und Details, Software eines Rechners, Software finden und wer sie hat, fehlende Updates, Sammlungen, Pakete, Deployments mit der Ausgabe ihrer Schritte (`get_deployment_output`), Netzwerkgeräte, IP-Subnetze und ihre Adressen, die Windows-Update-Richtlinie eines Rechners mit ihren GPOs, Virtualisierungshosts mit ihren VMs (auf welchem ESXi-, XCP-ng- oder Hyper-V-Host eine VM läuft, auch VMs ohne Agent), Microsoft-Lizenzierung; Protokolldateien aus Quellen: auflisten, lesen, über Rechner durchsuchen (`list_log_sources`, `list_logs`, `read_log`, `search_logs`) |
| Operator | zusätzlich: Rechner scannen, Erreichbarkeit prüfen, aufwecken; Pakete verteilen und Deployments abbrechen; Pakete anlegen und Dateien hinzufügen; ein Skript auf Rechnern ausführen (`deploy_script`); Ereignisprotokolle von Rechnern lesen, auch die der Zielrechner eines Deployments während ihrer Installation (`query_event_log`, das Sicherheitsprotokoll nur mit Administrator-Token); freie IPs suchen, reservieren und freigeben; IP- und Gerätescan starten; Protokoll lesen |

**Pakete eines Assistenten brauchen einen Menschen.** Über MCP angelegte Pakete (`create_package`, `deploy_script`)
heißen `MCP: …`, sind als von einem KI-Assistenten angelegt gekennzeichnet und nie freigegeben. Der Assistent kann
ihnen Dateien hinzufügen – vom Server von einer Adresse geladen (auf Wunsch gegen eine SHA-256 geprüft), direkt als
Base64 bis 10 MB oder hochgeladen mit `PUT /api/packages/{id}/files/<Pfad>` – und nur seine eigenen Pakete ändern, nie
die von Menschen. Downloads (bis 2 GB) erreichen nur öffentliche Adressen; interne Server wie ein Artefakt-Server der
Builds müssen unter *Einstellungen → KI-Assistenten (MCP) → Interne Download-Hosts* eingetragen sein, und Loopback- und
Link-Local-Adressen (Cloud-Metadaten) sind immer gesperrt, auch nach Weiterleitungen. Will er ein nicht freigegebenes Paket verteilen, entsteht stattdessen eine Anfrage: unter
*Deployments → Warten auf Freigabe* sieht ein in der Oberfläche angemeldeter Administrator die Schritte mit ihren
Skripten, die Dateien und die Zielrechner und wählt *Freigeben und starten* oder *Ablehnen*; was sich inzwischen
geändert hat, wird nicht ungesehen freigegeben. Über die API lassen sich solche Pakete nicht freigeben, auch nicht mit
einem Administrator-Token. Freigegeben und unverändert verteilt der Assistent das Paket danach selbst; jede Änderung
zieht die Freigabe zurück. Neue Anfragen können einen Alarm auslösen (*Ein Deployment wartet auf Freigabe*), etwa per
Mail oder an Teams.

Andere Administrator-Aktionen (von Menschen angelegte Pakete ändern, Fernbefehle, Zugangsdaten, Einstellungen, Rechner
löschen) werden nicht angeboten, auch nicht mit einem Administrator-Token. Operator-Bereiche gelten wie in der API. Jede Aktion eines
Assistenten steht im Protokoll mit der Herkunft *MCP*, und die MCP-Hinweise kennzeichnen, welche Werkzeuge etwas
ändern, sodass Clients vorher nachfragen. Für Claude Code zum Beispiel:

```
claude mcp add --transport http inventory https://<server>/mcp --header "Authorization: Bearer inv_…"
```

Die Einstellungsseite zeigt die Adresse des eigenen Servers und den Eintrag für VS Code (`.vscode/mcp.json`). Andere
Clients nehmen dieselbe Adresse und denselben Header in ihrem eigenen Konfigurationsformat.

### KI-Chat (eigener KI-Endpunkt)

Ohne Claude oder einen anderen MCP-Client kann Inventory einen eigenen Chat anzeigen: Ein Knopf in der Kopfleiste öffnet
rechts eine Leiste, die beim Wechsel zwischen Seiten offen bleibt. Sie spricht mit einem KI-Endpunkt Ihrer Wahl und
nutzt dieselben Werkzeuge wie der [MCP-Server](#ki-assistenten-mcp), beantwortet also „welchen Rechnern fehlen Updates“
oder „starte einen Gerätescan“ wie ein externer Assistent.

Der Chat ist aus. Ausgeschaltet ist er unsichtbar – kein Knopf, keine Leiste, keine Berechtigung, keine Hilfe –, bis auf
seinen Schalter unter *Einstellungen → KI-Chat*. Dort schaltet ihn ein Administrator ein und trägt den Endpunkt ein: jeder
Endpunkt mit der Chat-Completions-Schnittstelle von OpenAI und Function Calling (OpenAI, Azure OpenAI v1, Ollama, LM Studio, vLLM,
LiteLLM, OpenRouter, Mistral und andere), dazu das Modell und bei Bedarf den API-Schlüssel (verschlüsselt gespeichert).
*Testen* prüft, ob das Modell Werkzeuge aufruft. Der Knopf erscheint ohne Neustart, sobald Endpunkt und Modell eingetragen
sind. Solange der Schalter in der Oberfläche noch nie gespeichert wurde, schaltet auch
`"Inventory": { "Chat": { "Enabled": true } }` in der `appsettings.json` (der Schalter vor 0.58) den Chat ein.

- **Daten verlassen den Server.** Fragen und alles, was die Werkzeuge dazu liefern (Rechnernamen, Benutzer,
  IP-Adressen, Software), gehen an den Endpunkt. Wählen Sie einen, den Ihre Organisation für diese Daten freigegeben
  hat, am besten einen im eigenen Netz.
- **Dieselben Rechte wie der Benutzer.** Der Chat handelt als der angemeldete Benutzer: Rolle, Operator-Bereich und die
  Spalte *MCP* unter *Berechtigungen* bestimmen, welche Werkzeuge er bekommt. Wer ihn überhaupt öffnen darf, regelt die
  Berechtigung *KI-Chat nutzen* (Vorgabe: Betrachter). Der Schalter für externe MCP-Clients muss dafür nicht an sein.
- **Aktionen erst nach Bestätigung.** Werkzeuge, die nur lesen, laufen direkt; alles, was etwas ändert (Scans, Wecken,
  Verteilungen, Reservierungen, Plugin-Aktionen), zeigt eine Karte mit Werkzeug und Argumenten und läuft erst nach
  *Ausführen*. Jeder Werkzeugaufruf steht im Protokoll, mit dem Benutzer und der Quelle *KI-Chat*.
- **Unterhaltungen pro Benutzer.** Jeder sieht nur seine eigenen Unterhaltungen; Unterhaltungen ohne neue Nachricht
  werden nach der Aufbewahrungszeit entfernt (Vorgabe 90 Tage, 0 behält sie). Ohne Anmeldung wird nichts gespeichert:
  Eine Unterhaltung endet, wenn die Seite neu geladen wird.

Der Chat erreicht die Werkzeuge über die eigene `/mcp`-Adresse des Servers. Klappt das mit der Adresse, auf der der
Server lauscht, nicht (etwa bei einer besonderen Bindung), tragen Sie unter *Adresse des eigenen MCP-Servers* die
vollständige URL ein. Sie muss ein Endpunkt sein, auf dem dieser Server lauscht (Schema, Adresse und Port, Pfad `/mcp`):
Der Chat schickt das Token des Benutzers nirgendwo anders hin, auch nicht an einen anderen Dienst auf demselben Rechner,
und nimmt dafür keinen Proxy.

### Fotos auslesen (KI)

Ab Werk ausgeschaltet. Unter *Einstellungen → Fotos auslesen (KI)* kann ein Administrator ein KI-Modell die
Typenschilder und Aufkleber auf [Fotos](#fotos) lesen lassen: Modell, Artikelnummer, Seriennummer, Inventarnummer,
IP-Adresse und Name. Gelesen wird nach dem Hochladen im Hintergrund, ein Foto nach dem anderen; *Jetzt auslesen* holt
ältere nach.

- **Von selbst ändert sich nichts.** Das Foto zeigt das Gelesene neben dem Inventar: *neu* (das Inventar hat noch keinen
  Wert), *weicht ab* oder *stimmt überein*. Gespeichert wird ein Wert erst mit *Übernehmen*; das verlangt die
  Berechtigung, Geräte oder Rechner zu bearbeiten, und steht im Protokoll. Bei Rechnern lässt sich nur die
  Inventarnummer übernehmen, weil Modell und Seriennummer vom Scan kommen; IP-Adresse und Name werden nur verglichen.
- **Mehrere Geräte auf einem Foto** werden an Seriennummer, Inventarnummer, MAC-Adresse, IP-Adresse oder Name
  unterschieden. Passt nichts, wählen Sie das Gerät unter *Gehört zu*. Zeichen, die auf einem Aufkleber gleich aussehen
  (O und 0, B und 8), gelten nicht als Abweichung.
- **Rahmen auf dem Foto** zeigen, wo welches Gerät ist. Ein Klick auf den Rahmen oder auf seine Nummer in der Liste
  darunter hebt das Gerät mit seinen Werten hervor. Ein gestrichelter oranger Rahmen heißt: noch keinem Gerät zugeordnet.
  *Rahmen anpassen* verschiebt, vergrößert, ergänzt und entfernt sie mit Maus, Finger oder Pfeiltasten; eine neue
  Auswertung ersetzt sie. Ob die Positionen stimmen, hängt vom Modell ab; liefert es keine brauchbaren, gibt es keine Rahmen.
- **Kleingedrucktes wird zweimal gelesen.** Nach dem ganzen Foto bekommt das Modell von jedem gefundenen Gerät einen
  vergrößerten Ausschnitt (höchstens 20 je Foto), weil es sich bei kleinen Seriennummern sonst leicht verliest. Zeigt ein
  Ausschnitt ein anderes Gerät, zählt er nicht. Das dauert länger und braucht je Gerät eine weitere Anfrage; abschalten
  lässt es sich mit *Jedes Gerät vergrößert noch einmal lesen*.
- Die Übersicht zeigt an jedem Foto die Zahl der Hinweise; *Hinweise als erledigt markieren* nimmt sie weg.

**Endpunkt:** Vorgabe sind Adresse und Schlüssel des KI-Chats, auch wenn der Chat selbst ausgeschaltet ist, auf Wunsch mit
einem anderen Modell. *Eigener Endpunkt für Fotos* schickt sie woandershin, mit eigenem Modell und Schlüssel; der
Schlüssel des Chats geht nie dorthin. Das Modell muss Bilder lesen können: *Verbindung testen* schickt einen kleinen
Testaufkleber und prüft die Antwort. Jedes Foto geht mit allem, was darauf zu sehen ist, an diesen Endpunkt; verwenden
Sie deshalb einen, den Ihre Organisation für diese Daten erlaubt.

### Plugins

Plugins erweitern Inventory um Dinge, die nicht ins Produkt gehören: eine Seite für ein hauseigenes System, einen
Reiter auf der Rechnerseite, eine Aktion wie „Ticket anlegen“ oder „In OU verschieben“, einen regelmäßigen Abgleich mit
einem anderen System oder Werkzeuge für [KI-Assistenten](#ki-assistenten-mcp). Ein Plugin ist eine .NET-10-Klassenbibliothek
(eine Razor-Klassenbibliothek, wenn es Seiten oder Reiter mitbringt), gebaut gegen das Paket `Inventory.Plugins`, das
jedem Release beiliegt.

| Erweiterungspunkt | Was er ergänzt |
|---|---|
| `PluginNavItem` + Komponente mit `@page` | eine Seite mit eigenem Menüeintrag; `MinRole` blendet nur den Menüeintrag aus, die Seite selbst schützt `@attribute [Authorize(Policy = PluginPolicies.Operator)]` |
| `PluginComputerTab` | einen Reiter auf der Rechnerseite (bekommt `ComputerId`) |
| `PluginSettingsSection` | einen Abschnitt unter *Einstellungen* |
| `IComputerAction` | eine Aktion für ausgewählte Rechner: im Menü *Aktionen* der Liste, auf der Rechnerseite, über `POST /api/plugins/actions/{id}` und das MCP-Werkzeug `run_plugin_action` |
| `IPeriodicJob` | regelmäßige Arbeit, z. B. ein Abgleich; läuft nie doppelt, Fehler stehen auf der Plugin-Seite und können einen Alarm auslösen |
| `PluginMcpTools` | MCP-Werkzeuge, nach Rolle gefiltert wie die eingebauten |
| `CustomField` + `InventoryScript` / `ICustomFieldStore` | eigene Inventardaten je Rechner, siehe unten |

Einstieg ist eine Klasse mit `IInventoryPlugin`, gekennzeichnet mit `[assembly: InventoryPlugin(typeof(MeinPlugin), ApiVersion = "1.0")]`.
In `ConfigureServices` meldet sie ihre Beiträge und Dienste an; sie kann Dienste des Servers wie `ComputerService`,
`CollectionService`, `SettingsService` oder `AuditService` nutzen (dazu `Inventory.Core.dll`/`Inventory.Data.dll` aus der
Installation mit `Private=false` referenzieren; das ist keine stabile Schnittstelle und kann sich mit Updates ändern).
Aktionen beachten eine Mindestrolle und die Operator-Bereiche und stehen im Protokoll. Ein vollständiges Beispiel
liegt im Repository unter `samples/Inventory.Plugin.Sample`.

**Eigene Inventardaten.** Ein Plugin meldet Felder an (`CustomField`: Schlüssel `<Plugin-Id>.<Name>`, Titel, Typ Text,
Zahl, Datum oder Ja/Nein) und füllt sie auf einem von zwei Wegen:
- mit einem `InventoryScript`: PowerShell, das nach jedem erfolgreichen Scan auf dem Rechner läuft (als zweiter Auftrag
  über denselben Weg, mit derselben Prüfung des Zielnamens, nur wenn der Rechner unter seinem eigenen Namen geantwortet
  hat) und ein JSON-Objekt ausgibt, z. B. `@{ version = '1.2' } | ConvertTo-Json -Compress`. Eine unbrauchbare Ausgabe
  lässt die bisherigen Werte stehen; letzter Lauf und Fehler stehen beim Rechner;
- mit `ICustomFieldStore.SetAsync` aus dem eigenen Code des Plugins, etwa aus einem Auftrag, der eine CMDB abgleicht.

Die Werte erscheinen auf der Rechnerseite unter *Eigene Daten*, als zuschaltbare Spalten (*Spalten*) und in der Suche der
Rechnerliste, in Sammlungsregeln (*Eigenes Feld*), als Berichtsspalten, im Änderungsverlauf des Rechners (Kategorie =
Name des Plugins), in `GET /api/computers/{id}` (`customValues`) und in den MCP-Werkzeugen `get_computer` und
`search_computers`. Sie werden mit dem Rechner gelöscht und sind Teil des Exports.

**Installieren:** die Build-Ausgabe in einen eigenen Ordner unter `C:\ProgramData\Inventory\plugins\` kopieren – die
Haupt-DLL heißt wie der Ordner, z. B. `plugins\Contoso.Tickets\Contoso.Tickets.dll` –, unter *Plugins* einschalten
(Administratoren) und den Dienst neu starten. Assemblies, die der Server selbst hat (ASP.NET Core, MudBlazor, Inventory.*),
kommen immer vom Server; nur zusätzliche Abhängigkeiten aus dem Plugin-Ordner. Die Plugin-Seite zeigt Zustand, Beiträge,
Aufträge, den Herausgeber laut Zertifikat einer signierten DLL (nicht gegen die Datei geprüft) und eine SHA-256-Prüfsumme
über alle Dateien des Plugin-Ordners.

**Kompatibilität und Sicherheit:** Der Server lädt ein Plugin nur, wenn seine API-Version dieselbe Hauptversion und
höchstens die Nebenversion des Servers hat; sonst zeigt er den Grund. Ein Plugin läuft mit allen Rechten des
Inventory-Dienstes. Schalten Sie nur Plugins ein, denen Sie vertrauen: Ändert sich eine seiner Dateien, bleibt das Plugin
aus, bis ein Administrator es erneut einschaltet. Fehler beim Laden oder in einem Auftrag betreffen nur dieses Plugin.

## Umzug auf einen anderen Server (Export und Import)

*Einstellungen → Export und Import* schreibt den vollständigen Stand einer Installation in eine ZIP-Datei und spielt
ihn in eine andere ein – etwa von einem Vorführ-Laptop auf den Produktivserver. Anders als die tägliche Sicherung ist
der Export nicht an den Rechner gebunden und taugt damit auch als Sicherung, die sich überall zurückspielen lässt.

**Export.** Eine Passphrase wählen (mindestens 8 Zeichen) und entscheiden, ob die Paketdateien dazugehören. Die Datei
enthält die Datenbank – Rechner mit Inventar und Verlauf, Pakete, Sammlungen, Zeitpläne, Deployments, Berichte,
Alarmregeln, Benachrichtigungskanäle, Anmeldedaten, Virtualisierungs- und Lizenzdaten, Netzwerkgeräte, Einstellungen,
API-Tokens und das Protokoll –, die Fotos der Geräte und auf Wunsch die Paketdateien (`repository`). Gespeicherte Passwörter,
Webhook-Adressen, SNMP-Communities und -Benutzer und das Anmeldegeheimnis für Agenten sind mit der Passphrase verschlüsselt
(PBKDF2-SHA256 und AES-GCM); kein Geheimnis steht im Klartext in der Datei. Die Datei lässt sich einmal herunterladen.

**Import.** Inventory auf dem neuen Server installieren, als Administrator anmelden, die Exportdatei auswählen und die
Passphrase eingeben. Inventory prüft Datei und Passphrase, lehnt Exporte einer neueren Version ab, bringt die Daten auf
das eigene Datenbankschema und verschlüsselt die Geheimnisse mit den Schlüsseln des neuen Servers. Der Import
**ersetzt** dann beim nächsten Start alle Daten der Installation: *Jetzt neu starten* startet den Dienst neu (über die
Wiederherstellungsoptionen, die das Setup einträgt); ohne Dienst Inventory beenden und starten. Die bisherige
Datenbank mit ihren Fotos – und die bisherigen Paketdateien, wenn der Export eigene mitbringt – bleibt in `backups\before-import-…`
erhalten. Mehrere Installationen zusammenzuführen ist nicht vorgesehen.

Nicht Teil des Exports:

- die Konfiguration des Servers (`appsettings.json`: Port, Anmeldung, erlaubte Gruppen und Rollen, OIDC, Zertifikat) –
  sie wird auf dem neuen Server eingerichtet;
- die täglichen Sicherungen, Downloads und Zwischenspeicher;
- Einstellungen, die zum alten Rechner gehören, wenn der Import von einem anderen kommt: die Serveradresse für Agenten,
  HTTPS (Port, Adresse, Zertifikat), die Serveradressen der Netzwerkkarte und der letzte Lauf der AD-Synchronisation und
  des Heartbeats;
- die Download-Seite für den Agenten ohne Anmeldung: sie ist nach jedem Import geschlossen und muss bewusst wieder
  geöffnet werden;
- Agenten: ihre Rechner kommen mit, aber installierte Agenten melden sich weiter beim alten Server, bis sie vom neuen
  aus neu verteilt werden (*Einstellungen → Agenten*).

## Roadmap

[ROADMAP.md](ROADMAP.md) (englisch) beschreibt, was für die nächsten Versionen geplant ist – robustere Verteilung (Neustart mit Fortsetzung, Erkennungsregeln, Deinstallation, Wartungsfenster), Rollen, tieferes Inventar und Compliance, Alarme und Berichte – jeweils mit Begründung und dem, was bewusst wegbleibt. Jeder Punkt ist ein GitHub-Issue in den Meilensteinen [v0.2](https://github.com/erSitzt/inventory/milestone/1), [v0.3](https://github.com/erSitzt/inventory/milestone/2) und [v0.4](https://github.com/erSitzt/inventory/milestone/3).

## Lizenz

[MIT](LICENSE). Inventory verwendet unter anderem MudBlazor (MIT), Cytoscape.js (MIT), Entity Framework Core und ASP.NET Core (MIT) sowie
SQLite (Public Domain). HEIC-Fotos öffnet [libheif](https://github.com/strukturag/libheif) (LGPL-3.0), das unverändert
als eigene Datei beiliegt (`wwwroot/lib/libheif`). Ausschnitte aus Fotos schneidet
[SkiaSharp](https://github.com/mono/SkiaSharp) (MIT) zu.
