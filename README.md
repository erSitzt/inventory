<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset="docs/logos/logo-dark.png">
    <source media="(prefers-color-scheme: dark)" srcset="docs/logos/logo.png">
    <img src="docs/logos/logo.png" alt="Inventory" height="80">
  </picture>
</p>

# Inventory

**English** · [Deutsch](README.de.md)

Inventory and software deployment for Windows computers in a single application – agentless, using stored
credentials. The user interface is available in English and German; translations into other languages are welcome
(see [Languages](#languages)).

![Overview](docs/screenshots/en/overview.png)

## Features

Every feature below comes with a picture of the page that belongs to it. The pictures come from simulation mode
(`Inventory:Simulate`), which shows a sample environment without real computers.

- [Overview and trends](#overview-and-trends) · [Computer list](#computer-list) · [Global search](#global-search) ·
  [Inventory per computer](#inventory-per-computer) · [Security and configuration](#security-and-configuration) ·
  [Updates and patch status](#updates-and-patch-status) · [Software and apps](#software-and-apps) ·
  [Change history](#change-history) · [Network devices](#network-devices) · [Network map](#network-map) · [IP addresses](#ip-addresses) · [Virtualization](#virtualization-and-vcenter)
- [Collections and maintenance windows](#collections-and-maintenance-windows) · [Packages and steps](#packages-and-steps) ·
  [Detection, prerequisites and user notice](#detection-prerequisites-and-user-notice) ·
  [Ready-made packages](#ready-made-packages) · [Importing from PDQ Deploy](#importing-from-pdq-deploy)
- [Deploying a package](#deploying-a-package) · [Pilot group first](#pilot-group-first) ·
  [Schedules and required deployments](#schedules-and-required-deployments) ·
  [Remote command and remote access](#remote-command-and-remote-access) · [Event logs](#event-logs) · [Log files](#log-files)
- [Saved reports](#saved-reports) · [Alerts and notification channels](#alerts-and-notification-channels) ·
  [Licence counting](#licence-counting) · [Microsoft licensing](#microsoft-licensing) · [Audit trail](#audit-trail)

### Overview and trends

The start page (picture at the top) shows how many computers are online and scanned, what needs attention (firewall
off, no real-time antivirus, pending updates, pending reboots, warranties ending within 90 days …), the operating
systems and the latest deployments. One value per day is kept for the key figures, so the overview also shows 30-day
trends, deployments per week and the age of the last scans.

### Computer list

![Computer list](docs/screenshots/en/computers.png)

Computers are added by hand, imported from Active Directory or enrol themselves through the [agent](#agent). The list
shows reachability, the last scan and security indicators, and offers
actions for the selection: scan, deploy, run a command, wake, install the agent. Reachability can be checked on a
regular heartbeat (computers with name anomalies are skipped). Optionally the heartbeat then scans every computer that
is online and whose last successful scan is older than a configurable number of hours (default 24): a computer that was
switched off or on the road at the scheduled scan is caught up as soon as it is reachable again.

When a scan does not get through, the list names the cause instead of just *failed*: the computer is offline, the DNS
does not know the name, the address from the DNS now belongs to another computer (which one, if it says), a VPN address
that is unreachable or reassigned, the agent did not pick up the job, access denied or blocked. The first ones are no
error: they are shown grey, explained on the computer's page, and the next scan catches up. Only access denied, blocked
and unknown errors count as *Scan failed* on the overview, in the filter and in the alerts; the filter *Scan not possible*
lists the rest. The address ranges of the VPN are set under *Settings → Scanning and reachability*; Inventory finds out the cause right after the
failed scan by checking who answers at the address. If another computer runs an agentless scan (stale DNS entry,
renamed computer), its inventory is not stored with the listed computer, unless the target name check is switched off.
What the agent delivers always comes from its own computer and is stored, even under another name (the computer was
renamed then). The column *Last successful scan* shows when the computer was last
captured completely, and the tab *Scans* on its page lists its last 100 scans with result, duration and message.

Filters combine: pick a collection, any number of conditions (online, updates pending, firewall off, with agent …) that a
computer must all meet, one or more device types, and add a search term on top. The choice is part of the address
(`computers?collection=3&filter=online,updates&type=laptop&q=pc-01`), so a view can be bookmarked or shared.
The same holds across the interface: tabs, searches, filters and the selected entry are kept in the address (e.g.
`computers/12?tab=software&q=office`, `updates?kb=KB5034441`, `audit?user=admin&from=2026-11-01`). Reloading the page
keeps the view, and *Back* returns to the previous page instead of stepping through every tab or keystroke. Tables
remember the chosen rows per page in the browser. Chrome and Edge can install the interface as an app in its own window over HTTPS
(*Install* in the address bar); it still needs the server, there is no offline mode. Every December string lights hang
along the bottom edge of the app bar and swing when the mouse touches them, and it snows; *Appearance* in the app bar hides this in the
browser until next December. With reduced motion set in the operating system, only the lights are shown.

![Info card of a computer](docs/screenshots/en/computer-card.png)

Wherever a computer name appears – deployment targets, updates, software, changes, *Search log files*, licences, the
audit log – a small ⓘ sits next to it. Hovering it opens a card with IP address, DNS name, logged-on and primary user,
organizational unit, operating system and model; a click keeps it open until you click elsewhere. Names, IP and MAC
addresses have a copy button that appears on hover; copying also works without HTTPS. Lists for picking target computers
(deploy, remote command, *Search log files*) and the targets of a deployment show *IP · user · OU* in a second line, so
non-descriptive names become recognizable. *Columns* chooses what the computer list shows – besides the standard
columns also OU, primary user, DNS name, description, location, owner and the custom fields of plugins; the browser
remembers the choice.

### Global search

![Global search](docs/screenshots/en/search.png)

The field at the top of every page (*Ctrl K*) searches everything at once and lists the hits by type: computers,
devices, subnets, software, pending updates, packages, deployments, collections, reports, schedules, licences,
virtualization hosts and – for administrators – log sources. Arrow keys and Enter open a hit; Enter without a selection
opens the results page (`search?q=…`), where chips narrow the hits to one type.

Computers are found the same way everywhere – in the global search, the computer list, the target lists for deploy,
remote command and *Search log files*, and the updates by computer: by name, DNS name, IP address, logged-on or
primary user, organizational unit, description, operating system, model, serial number, asset data and the custom
fields of plugins; the global search also checks the addresses of further network adapters. A hit outside the visible
columns says why it matches (e.g. *Serial number: 5CG1234XYZ*). Several words must all match (`laptop mueller`); `*` stands for any characters and then
has to match the whole value (`10.0.1.*`, `*-lt-*`). An IP address also finds the subnet it belongs to.

### Inventory per computer

![Computer details](docs/screenshots/en/computer-detail.png)

The inventory scan reads system, operating system, processor, software, hotfixes, disks, network, services (with
delayed and trigger start and the exit code of stopped ones), local users and administrators. **Asset data** – owner, location, cost center, inventory number, purchase date, end of
warranty, tags and notes – is edited on the page, through the API or by importing a CSV table (the computer export can
be edited and read back in). The **primary user** is whoever had an interactive session (console or Remote Desktop) on
the most days during the scans of the last 30 days; accounts stored as credentials, services and scheduled tasks never
count. The *Profiles* tab lists the user profiles.

![Hardware](docs/screenshots/en/hardware.png)

**Hardware and platform security**: device type (desktop, laptop, server, virtual machine), UEFI and Secure Boot, TPM,
BitLocker per volume, graphics, memory modules and free slots, physical disks with type and health, battery health,
monitors and printers.

**Network printers of the users**: which shared printers each user is connected to, which one is the default, and whether a
Group Policy assigns them – as *deployed printer* or through the preferences – with the name of the policy. If a policy no
longer assigns a printer but the connection is still there, the policy it came from before stays visible; that needs one
scan from the time it was assigned. For connections without a policy, Windows does not record whether the user, a logon
script or a program made them. The scan only reads what Windows keeps on the computer itself. Connections can only be read
while the user is logged on; those of other users are kept from an earlier scan.

**Licensing data** (tab *Licensing*): processor sockets and physical cores per socket, Windows edition and licence
channel (OEM, retail, MAK, KMS), server roles and features, SQL Server instances with edition and version, and for
virtual machines the host they run on. A Hyper-V host lists its virtual machines, and for running guests what their
integration services report: host name, operating system and IPv4 addresses, with the prefix where the guest's network
configuration has one; a VM that is off keeps its last report. Each VM is matched to its inventoried guest by the BIOS
UUID (cloned VMs with the same UUID by the VM name or the host name the guest reports), otherwise by the Hyper-V host
that the guest itself names through its integration services, and the failover cluster is recorded. Everything is read-only; values that cannot be read are kept from the previous scan.
These fields are also available in dynamic collections and in the computer report.

### Security and configuration

![Security](docs/screenshots/en/security.png)

Firewall, antivirus and Windows Update status, plus the system configuration: Remote Desktop and network level
authentication, User Account Control, SMB 1, Credential Guard, memory integrity, LSA protection, the built-in
administrator account (active, password age), Windows activation, last logon and password age of local accounts. All
of it is available as collection rules – "computers with SMB 1 enabled" is one rule.

### Updates and patch status

![Updates](docs/screenshots/en/updates.png)

Pending updates per computer with KB number, classification and severity; an overview per update (which computers
miss it) and per computer (who has no pending security updates), CSV export and collection rules for installed
hotfixes and pending updates. *Install …* starts a deployment of the update to the computers that miss it, using the
**Windows Update** step: it searches, downloads and installs from the source configured on the computer (WSUS or
Microsoft Update) – all updates, only security and critical ones, or specific KB numbers. Works via SMB + service or
agent, not over WinRM. For particular computers, *Install …* on the computer page (section *Pending updates*) and
*Install pending updates* in the actions of the computer list deploy all pending updates, or only security and critical
ones, followed by a restart only if one is pending (with five minutes' notice to the logged-on user) – or without any
restart: then the updates finish with the next restart. Inventory never restarts in that case; restart policies that
Windows Update itself follows (group policy, active hours) still apply.

**Windows Update policy**: the scan reads the effective policy of each computer – the values under
`Policies\Microsoft\Windows\WindowsUpdate` (Group Policy) and the update policy from Intune – and, from the computer's
Resultant Set of Policy, the GPO each value comes from and lower-ranked GPOs that set it too. The *Security* tab shows
source (WSUS server or Microsoft Update), WSUS target group, automatic updates with their schedule, every setting with
its GPO, a warning when an overruled GPO sets a value differently, the time Group Policy was last applied and the domain
groups – nested ones included – the computer applied it with. *Updates → Policies* groups all computers by policy (same
values from the same GPOs), so it shows at a glance which servers get which ring. Reports have columns for update
source, WSUS target group, automatic updates, update GPOs, conflicts and the groups; collections can filter on
*Windows Update GPO*, *WSUS target group* and *Group for Group Policy*, and changed values appear in the history.
Reading the GPOs needs the runner to run as administrator or Local System (agent, SMB + service).

### Software and apps

![Software overview](docs/screenshots/en/software.png)

The software overview counts every program across all computers, by name and version, and leads to the computers that
have it. *Uninstall …* removes a program from them: silently for MSI, Inno Setup and NSIS setups and for programs with
a registered silent command, followed by a check that it is really gone. Filters limit the list to device types
(desktop, laptop, server …), a collection, or programs installed for all users or per user; the counts, the computers
shown, *Uninstall …* and the CSV export follow them.

![Apps](docs/screenshots/en/apps.png)

**Apps (MSIX/AppX, Store)**: the scan records the computer's app packages and whether they are provisioned for new
users; collections can filter on them, and a *remove app* step removes an app for all users and, if wanted, for future
ones. Parts of Windows and runtime libraries are left alone, and a name that matches too much removes nothing.

**Windows features and WSL**: the scan records which optional Windows features are turned on, named as DISM lists them
(e.g. `NetFx3`, `Microsoft-Hyper-V-All`), on the computer's *Windows features* tab. If the Windows Subsystem for Linux is
set up, the *WSL* tab shows its version and the users' distributions with WSL version, size and last use – the last
change of the distribution's virtual disk, so WSL 2 only. Distributions belong to one user and can only be read while
that user is logged on; those of other users are kept from an earlier scan. Collections can filter on *Windows feature*,
*WSL installed*, *WSL: days since last use* and *WSL distribution*, for example all computers on which WSL ran in the
last 30 days.

### Change history

![Changes](docs/screenshots/en/changes.png)

Every scan is compared with the previous one: installed, removed and updated software, hotfixes, services, local
administrators, Windows features, WSL distributions, network printers, the Windows Update policy, hardware and system configuration appear as changes with time – per computer on its *History* tab and
for all computers on *Changes*. A hotfix that drops out of the list is shown as *superseded*: Windows lists only the
current cumulative update, so last month's one disappears with the new one.

### Network devices

![Network devices](docs/screenshots/en/devices.png)

Printers, switches, routers, firewalls, access points, storage, Linux servers, hypervisors, cameras, IP phones and UPS
units: the server scans the address ranges you enter (CIDR, from–to or single addresses, at most 4096 per range) and
finds out what answers – without signing in to the devices and without an agent:

- **Ping and common ports** (30 TCP ports such as SSH, HTTP/HTTPS, SMB, RDP, IPP, JetDirect 9100, RTSP, SIP).
- **SNMP** with the SNMPv3 users and communities you store under *SNMP access* (encrypted; `public` if none): name,
  description, location, contact, uptime, model, serial number and firmware (ENTITY MIB), router and switch detection
  (IP forwarding, bridge MIB) and the ARP table of routers, which supplies MAC addresses for devices in other subnets.
  Printers report their **supplies and page count** (printer MIB), UPS units their model (UPS MIB), Sophos firewalls
  model, firmware, serial number and the uptime of the device rather than of its SNMP agent (SFOS-FIREWALL-MIB).
- **Model, product number, serial number and firmware** each come from the first source that has a value: a MIB of the
  device itself (printer, UPS, NAS, Sophos firewall), the chassis entry of the ENTITY MIB, the table of known sysObjectIDs in
  [`models`](models) for devices without ENTITY MIB (such as the HP 1810 and 1820), and patterns for the sysDescr of
  Comware, ProCurve/ArubaOS-Switch and HP Web-Smart switches. The device page shows the source next to each value; a
  value from a better source stays when that source does not answer once. Each of the four can be set by hand under
  **Edit** (for example the serial number from the label); the scan then no longer overwrites it unless a different device
  (another sysObjectID) answers at the address; the device page marks a different scan value and resets the field to
  it. Administrators add their own sysObjectID entries under
  **Settings › Device models** or with **Add to the sysObjectID table** on a device page; they take precedence over the
  shipped table.
- **SNMPv3** (USM) is tried first, then the communities with v2c and v1. Authentication: MD5, SHA-1, SHA-256, SHA-384,
  SHA-512; privacy: DES, AES-128, AES-192, AES-256. For AES-192/256 there are two ways to extend the key: the
  Blumenthal draft (Net-SNMP `AES-256`) and the Reeder draft used by Cisco and others (*AES-256 (Cisco)*, Net-SNMP
  `AES256C`); they differ only with MD5 and SHA-1. Passwords need at least 8 characters. SNMPv3 users apply to all
  ranges; a range can have its own communities. A user with a wrong password or unknown name costs a few milliseconds
  (the device says so), a wrong privacy password or AES variant costs a timeout per device, because the device
  drops what it cannot decrypt. The **timeout** per SNMP request (each is tried twice) is 1.2 s by default and can be
  set from 0.5 to 10 s under *SNMP access*, and per range in the range dialog: large stacks or a busy core switch may
  need more, but every address in the range that does not answer SNMP then takes longer as well.
- **LLDP neighbors and MAC tables** of switches (LLDP MIB, Q-BRIDGE or BRIDGE MIB, port names from the IF MIB): the
  detail page of a switch lists its ports with the neighbor each one reports and the computers and devices learned
  there; ports that lead to another switch or router only show how many addresses pass through. A port counts as such
  an uplink if LLDP reports a switch or router there, or if the MAC address of another known switch was learned on it.
  Every device and every network adapter on the computer page shows the **switch port** it is connected to (from LLDP,
  otherwise from the MAC tables; with the phone or access point in between, if any), and the MCP tool `get_computer`
  returns it too. A computer scan reports only adapters with an IP address, so the dock or USB adapter of a notebook last
  scanned at home would be missing: Inventory remembers the adapters of earlier scans for 180 days, lists them on the
  computer page under *Seen in earlier scans* with their switch port, and counts them for the computer at switch ports
  as long as no other computer has that adapter now (a shared dock counts for the computer that had it last). A device
  that names a computer over LLDP (lldpd on Linux, some network cards and docks), or reports the MAC address of one of
  its adapters, is that computer, and the address it reports belongs to it. The scan also reads the **port list** of each switch (Ethernet ports and link aggregations from the IF
  MIB with link state, speed and the description configured on the switch), so free ports show up as well. From the
  MAU MIB it adds the medium in use (copper, fiber or direct attach cable) with the Ethernet type such as `1000BASE-SX`;
  on a dual-personality port that is the half currently active. On large switches this adds a few SNMP requests per
  scan (GETBULK from v2c on). For switches with link aggregations it reads which ports belong to which one and whether
  they carry traffic in it (IEEE8023-LAG-MIB with the LACP state, else the interface stack of the IF MIB), and whether
  the aggregation uses LACP (from the LACP state; on Comware from the HH3C-LAG-MIB). Addresses the switch learns on an
  aggregation count as passing through when its members lead to another switch, as LLDP runs over the members.
- **Stacks**: for HPE/Aruba stacking (HP stack MIB, e.g. 2920 and 2930M) and Comware IRF (HH3C stack MIB) the detail
  page lists the members with role, model, serial number, firmware and priority, and the stacking cables with their
  link: for IRF with the ports bound to each IRF port (e.g. `FortyGigE1/0/52`). It also says whether one cable may fail
  (ring) or whether a single cable failure would split the stack (chain). Members of an IRF may be different models.
  The MCP tool `get_switch_ports` returns the stack too. Aruba VSF and CX VSX are not read yet.
- **Hardware**: power supplies, fans and modules of a switch (ENTITY MIB) with model, serial number, the stack member
  they sit in and their state, including empty bays. The state comes from the alarms of the ENTITY-STATE MIB, on Comware
  from its own error status; switches that report neither show it as unknown. A fan that stands still while the
  switch is cool counts as fine: HPE reports it as disabled without an alarm. `get_switch_ports` returns the parts too.
- **Banners and web interface**: the SSH banner (gives away Ubuntu, Debian, RouterOS …), the title and server header of
  the web page, the realm of its sign-in prompt and the subject of its TLS certificate.
- **MAC vendor** from the public IEEE registry, for devices in the server's own subnet or behind a router that answers
  SNMP.
- **Windows computers** name themselves over SMB and are linked to the computer list; those missing from it are marked
  *Not inventoried* and can be taken over with *Add to computers* – one at a time on the detail page, or several at
  once in the list (select them, or filter by *Not inventoried* to take all of them). The new computer is named as it
  names itself over SMB (otherwise its DNS name or address) and is linked to the device right away; if a computer of
  that name already exists, the device is only linked. Linux servers are recognized too, but the computer list only
  inventories Windows.

![Device details](docs/screenshots/en/device-detail.png)

The detail page shows what each clue revealed and links to the device's web interface. A wrongly detected type can be
corrected by hand, and name and notes survive the next scan. A schedule with the action *Network device scan* keeps the
list current, the alert rule *A new device appears on the network* reports newcomers, and the list exports as CSV and
through the API (`/api/devices`).

![Address ranges](docs/screenshots/en/device-ranges.png)

The scan contacts every address of a range on 30 ports; an intrusion detection system may report it as a port scan, so
let the network team know. Routed subnets need to be reachable from the server (ICMP, the ports above, UDP 161 for
SNMP).

#### Photos

Network devices and computers carry photos: the type plate, labels with inventory number and IP address, the whole
rack. *Add photos* takes several files at once (JPEG, PNG, WebP and HEIC); on a phone or tablet *Take photo* opens the
camera. HEIC photos from iPhone and iPad are converted to JPEG on the way, also when they are uploaded from a Windows
computer whose browser cannot open them.
One photo can show several devices: open it, pick the others under *Also shows*, and it appears on each of them. A
computer and its entry in the device list share their photos. Adding and editing needs the permission *Add and edit
photos* (operators by default); everyone who sees the inventory sees the photos.

The browser scales a photo down to at most 3200 pixels, and position, camera and other metadata are removed before it is
stored. Remove a wrong assignment in the photo under *Shows*. The photo itself is kept; once it belongs to no device, it is
in the photo inbox again. The photos of a deleted device move there too. Only *Delete* removes the photo itself.
Network devices also have a field for your own inventory number (*Edit*), which the search finds.

An AI model can read the labels on the photos, see [Reading photos (AI)](#reading-photos-ai).

#### Photo inbox

**After a tour** through server and network rooms, add all photos at once under *Photo inbox* (up to 100 at a time) and
assign them afterwards: open a photo and choose the device. If the AI reads the photos, the inbox suggests the device by
serial number, inventory number, MAC address, IP address or name; *Accept all suggestions* assigns them in one go. A
feature that fits several devices is not used for a suggestion. *Delete* removes useless photos right in the inbox;
*Undo assignment* brings back a photo that was just assigned.

### Network map

![Network map](docs/screenshots/en/network-map.png)

![Network map, one subnet opened](docs/screenshots/en/network-map-expanded.png)

Subnets, routers, network devices and computers as an interactive diagram, derived from what is already known: the
address and mask of every computer's network adapters, the interfaces routers report over SNMP (`ipAddrTable`), the
CIDR ranges of the device scan and the default gateways of the computers. The device scan of all ranges also checks
these gateways; gateways that turn out to be the same box (shared interfaces, MAC address, serial number, SNMP name or
SNMP engine ID)
become one node, typically the central firewall in the middle with the subnets around it. Two devices with different
serial numbers (or, without one, different SNMP engine IDs) never become one on their own, even with the same SNMP name
or an address both report, such as the default VPN addresses of every Sophos firewall; only a merge by hand joins them. Switches, routers, access
points and phones that report each other over LLDP are connected by a dashed line; hovering shows the ports of both
ends. The scan also traces the
path from the server to one target in every subnet (ICMP with rising TTL, like `tracert`): consecutive hops connect
routers with each other, the last router before a subnet is taken as its gateway (so gateway addresses fall into place
even without SNMP), and a node for the Inventory server shows where it sits. The map starts with this
overview – each subnet as a card with its device types and counts. A click opens a subnet: infrastructure first, then
servers and storage, then peripherals, then the computers as a group that opens with another click. Search opens the
subnets of its hits, a subnet filter and the device types narrow the view, hovering highlights the connections,
subnets and routers can be dragged (the arrangement is kept in the browser), and the diagram exports as PNG. Subnets without a known mask
are assumed as /24 and drawn dashed. Under "Relevant networks", administrators define which networks belong to the
organisation (CIDR of any size or `192.168.10.x`, e.g. the company network and the VPN pools). The map then draws only
those; the home networks of notebooks are only counted under "Home and other networks", and traceroute and the gateway
check stay inside these networks. A gateway that serves several subnets is simply called "Gateway"; operators can name it with a click.
Gateways that belong to one device but show none of the signs above (such as the VLAN interfaces of a firewall that
does not answer SNMP and uses a different MAC address per VLAN) can be merged under "Merge gateways" (in every view of
the map and on the page of the device); the merge is kept until it is separated again there, and both appear in the
audit log. Routers and firewalls whose web interface shows the same TLS certificate are only suggested there (the button
shows how many): a wildcard or factory certificate can sit on several devices, so they become one device only after
"Merge", and "Not the same device" hides the suggestion until another device with that certificate turns up. The scan
also reads the certificate of the WatchGuard management port 4117 and of the Sophos admin port 4444, and tries TLS on an
HTTP port that rejects plain HTTP (such as 8080 on a WatchGuard Firebox). A WatchGuard is recognised by its
sysObjectID or, without SNMP, by the open port 4117, also at its virtual (VRRP) addresses. Switches built on Broadcom
FASTPATH (UniFi switches, EdgeSwitch, some Netgear models) report Broadcom's sysObjectID; their maker comes from sysDescr
or the MAC address instead, and Broadcom only when neither names one. Addresses such a switch learns on its CPU interface or on a bridge port it maps to no interface (65) are left out of the MAC table: they belong to the switch, not to a port. A device scanned under several addresses is one device everywhere, not only in the subnets: the cabling,
the switch ports and the path show one node with all its addresses (the path search finds it under each of them), and
the device page lists the other addresses with the evidence. The diagram uses [Cytoscape.js](https://js.cytoscape.org/) (MIT licence), which
ships with the server.

The map has five views. **Cabling** (the default as soon as the device scan knows LLDP neighbors or MAC tables) draws
how switches, routers and firewalls are connected – solid lines from LLDP with the ports of both ends – and what is at
their ports according to the MAC tables: devices (three or more of one kind at a switch as one node, e.g. all phones),
the computers of each switch as one group, and hypervisor hosts with the number of their VMs. A virtual machine counts towards its host (Hyper-V, vCenter or XCP-ng); one whose host nobody
reports is shown as "host unknown", and if its address is at a port where only one host is connected, a dotted line
marks that host as the likely one. A click on a node lists its connections with their ports, the computers or VMs
with switch port and VLAN, and its findings; a VLAN filter and switches for the devices at ports and the port labels
thin the picture out. **Subnets** is the map described above. **Overview** puts key figures (switches, occupied ports,
VMs with and without a known host, findings) next to a dark version of the cabling and a list of findings: LLDP
neighbors that are not in the inventory (access points among them as one finding with their names and subnets; an ESXi
host that sends LLDP through its distributed switch counts as that host, with its name in place of a device), switches
connected to themselves outside their IRF ports (a cable between two of their own ports), VMs without a known host, ports with five or more addresses but no LLDP
neighbor (probably an unmanaged switch), devices that still answer SNMP v1/v2c although SNMPv3 users are configured,
switches without a MAC table, devices that answered SNMP before but no longer do although they are reachable (their
SNMP access for the server changed, so their ports are missing or out of date), and switches the last scan of their
range did not find. A click on a finding highlights its nodes. **Switch ports** shows the front of each switch: every port as a tile, colored by what is connected (uplink, hypervisor host, computer, phone, device, access
point, VMs without a known host, many addresses without LLDP neighbor, something not in the inventory, free). Where a
**port layout** exists for the model, the front and the rear are drawn after it, one below the other per stack member
(each member after its own model, so a mixed IRF works too): RJ45 jacks, SFP cages and wider QSFP cages in their real
groups, dual-personality ports as jack and cage side by side with the unused half dimmed (from the MAU-MIB), module bays
with the ports of their module or marked empty, power supplies, fans and stacking module with their state (a module
the switch reports no state for, as the 2930M for all but its master, counts as working when one of its ports has a
link), and the management port where the model has its jack. A split QSFP cage (breakout) shows its lanes as narrow
strips, each colored and selectable like a port, and counts as its lanes; the lanes of a cage that is not split (Aruba
CX lists 1/1/49:1 to :4 anyway) stay hidden and do not count. The details of the selected port stay in view while
scrolling down a long stack. Ports the switch does not report are hatched; other ports no layout places follow below.
Link aggregations (Trk, Bridge-Aggregation, lag) get a table instead: LACP or static, the members with their state (in
the bundle, not selected, no link), the other end from the LLDP of the members and how many links carry traffic;
aggregations without reported members are summed up below it; aggregations without members, link or anything behind
them are left out (switches with Broadcom FASTPATH such as UniFi list every possible one as 3/1 to 3/26). The members
are outlined in violet in the drawing, and a click on an aggregation highlights them. Management ports (oobm,
M-GigabitEthernet, mgmt) have a section of their own. A switch without ports (no SNMP answer, not found in the last
scan, no ports reported) is listed at the end with the reason, and a switch whose ports are from an earlier scan says so
above its drawing. Neither bundles nor management ports count towards
the free or used ports. The layouts
are JSON files in [`layouts/switches`](layouts/switches), one per model, matched by product number or model name (or a phrase such as
`5710 24SFP+` when the switch reports no product number and no single word is unique), and the source says whether a layout was checked on photos, over SNMP or only taken from the data sheet. Under *Switch
layouts* (button in the view, permission devices.edit) a layout can be adapted or created in Inventory: the editor
holds the models, the port blocks of front and rear and a JSON tab, and previews the draft on a real switch. For a
switch without a layout it starts with a draft from the ports the switch reports. Own layouts are kept in the database
and apply before the shipped ones; each model may be in one own layout only. Download one as JSON to add it to
`layouts/switches` by pull request. Without a layout the tiles are grouped by the port names (e.g. one block per stack member) and laid out by
an estimate: two rows with the odd ports on top, in groups of twelve, and the uplink ports at the end (24+4, 48+4) set
apart. A stack shows its members one below the other in the order of their ring, so neighbors sit on top of each
other, with the stacking cables drawn from port to port: on the front for IRF over QSFP+ ports, on the rear between
the stacking modules; a cable without link is dashed red. A stack whose ring is open or split is listed as a finding.
The view shows the location of the switch (its sysLocation, written as "building / room / rack"). Since a stack has
only one sysLocation, Operators keep the location of each member in Inventory, with the rack unit if they like:
members at one location are then drawn top to bottom by rack unit. For a single switch the form builds the command
that sets the sysLocation on the switch (ProCurve, Comware, Aruba CX, Cisco). Administrators set abbreviations for
buildings and sites under Settings → Locations of switches; the form warns about spelling variants of a known location
and about words like "left" that depend on the view.
A click on a port lists the LLDP neighbor,
link state, speed, description, VLANs and every address the switch learned there with its owner; ports worth a look
are listed below the front. **Path** answers "where is it connected?" for a computer, device, host, VM or MAC address:
the switch port with VLAN, the phone or access point in between or the host of a VM, the way from there over the
switches up to the gateway (firewall or router), and the evidence for each step (which switch learned which address,
which LLDP report, which hypervisor). A guessed host is marked as such; without a port the page lists possible reasons
(offline, not learned by any switch, unmanaged switches, switches outside the device scan). The MCP tool
`get_network_topology` returns the same cabling as text, optionally narrowed to one node and its connections;
`get_switch_ports` returns the ports of a switch, and `find_network_path` the path of a computer, device or address
with its evidence.

### IP addresses

![IP addresses](docs/screenshots/en/ip-addresses.png)

![One subnet with its address map](docs/screenshots/en/ip-subnet.png)

Used and free addresses per subnet, for the moment a new server needs an IP. Administrators add the subnets
(/20 to /30) with name, VLAN, gateway and excluded ranges such as the DHCP pool. Any network can be entered as CIDR;
the dialog also suggests the networks the inventory already knows from the computers' network adapters, the network
map, the device scan ranges and the virtual machines of a connected vCenter and of the Hyper-V hosts – so the VLANs of
servers outside the domain show up as well, as long as VMware Tools or the Hyper-V integration services report their
addresses. XCP-ng and Xen Orchestra report guest
addresses without a prefix: they mark the addresses as in use, but suggest no networks. Every
subnet is checked regularly (every 12 hours by default, or with *Scan now*): ping, the server's ARP table, and the
A and PTR records of the DNS zones stored in Active Directory, read over LDAP with the domain controller and
credentials of the [Active Directory synchronization](#active-directory) – read-only. If the directory cannot be read,
the server's resolver supplies the reverse names instead. Added to that is everything the inventory knows: all
addresses of the computers' network adapters, the network devices, the interfaces of routers, and the addresses that
virtual machines in vCenter, XCP-ng and on Hyper-V hosts report through their guest tools – also for servers that are
not inventoried.

Each address gets one status, and the evidence behind it is listed next to it:

| Status | Meaning |
|---|---|
| In use | answered ping or appeared in the ARP table within the last 30 days, is the gateway, a computer or device seen within 30 days has it, or a virtual machine reported it within 30 days |
| DNS only | an A record (or a PTR whose name points back here) exists, but nothing answered – switched off, or ping is blocked as on Windows by default |
| Stale | only old traces: a PTR whose name no longer resolves to this address (the typical leftover in reverse zones), a dynamic DNS record not refreshed for 30 days, a last answer or inventory sighting older than 30 days |
| Free | nothing at all |
| Excluded range / Reserved | in an excluded range, or reserved by someone |

The subnet page shows the addresses as a coloured map (red in use, orange DNS only, yellow stale, blue reserved, grey
excluded, green free; a click finds the address in the list below) and as a list with filters by status. *Find
free IPs* picks one or more free addresses – optionally a contiguous block, from the bottom or the top, and on request
also stale ones – and pings every candidate once more right before it is shown; whoever answers is skipped and marked
as in use. The result can be copied or reserved with a note (e.g. "new SQL server, ticket 4711") and an optional end
date; reserved addresses are never offered and are released automatically after that date. Operators scan and reserve,
administrators manage the subnets.

Scripts get the same through the API: `GET /api/subnets/<id>/free?count=3&contiguous=true` returns free addresses,
`POST /api/subnets/<id>/reservations` with `{"count": 1, "note": "web01"}` finds and reserves them in one step.

### Virtualization and vCenter

The page *Virtualization* lists the physical hosts with their virtual machines, grouped by cluster: Hyper-V hosts from
the inventory scan (with guest operating system and IPv4 addresses from the integration services) and ESXi hosts from a
VMware **vCenter**. Under *Settings → Virtualization* any number of systems can be set up – several vCenters, pool masters or Xen
Orchestra instances, each with a short name such as vcenter1 – and the page groups the hosts by platform, system and
cluster. For a vCenter, enter its address and a read-only account; the server reads hosts (sockets, physical cores, model, cluster) and virtual machines (BIOS UUID,
vCPUs, power state, guest name, IPv4 addresses from VMware Tools) through the vSphere API on a schedule or on demand and never changes anything there. A
self-signed certificate is accepted only by its SHA-256 thumbprint, which a failed run shows. Each virtual machine is
matched to its inventoried computer by the BIOS UUID, otherwise by its name; inventoried virtual machines that no host
lists are shown separately, because the licence calculation cannot place them.

**XCP-ng** (and Citrix Hypervisor) works the same way: enter the address of the pool master and an account – the
read-only role is enough – under *Settings*; the server reads the hosts (sockets, physical cores where the XAPI reports
them, model), the pool and the virtual machines (UUID, vCPUs, host, power state, guest name, OS and IPv4 addresses
from the guest agent) through the XAPI (JSON-RPC), read-only. A Xen guest reports the VM's UUID as its BIOS UUID, so matching works as
with VMware.

With **Xen Orchestra** the same pools can be read through its REST API instead, with an authentication token in place
of a password (store the token as the password of a credential; the user name is not used). Set up either the direct
XCP-ng connection or Xen Orchestra for the same pools, not both.

### Collections and maintenance windows

![Collections](docs/screenshots/en/collections.png)

Collections are static (picked by hand) or dynamic via rules such as "Chrome installed with version below 141". Rules
exist for software, apps, hardware, security state, updates, Active Directory, asset data, services, network and scan
age; `*` works as a wildcard with "equals", and "member of collection" combines collections (up to three levels deep).

For order, a collection can sit below a **parent collection** (e.g. by site or department, or outdated ones under one
node); the list shows them as an indented tree that can be collapsed, and the browser remembers what you collapsed. The parent
only arranges the tree: it does not contain the computers of its children, and rules are not inherited. Deleting a
collection moves its children up one level.

![Edit collection](docs/screenshots/en/collection-edit.png)

A collection can carry a **maintenance window** (weekdays and time of day); there is also a default window. Deployments
and schedules with the option "only within the maintenance window" hold back computers whose window is closed and start
them when it opens. A computer in several collections may run as soon as one of its windows is open.

### Packages and steps

![Package](docs/screenshots/en/package.png)

A package is a list of steps, each with conditions and error handling:

- **Installation** of an MSI or EXE from the package files, **command**, **PowerShell**, **copy files**, **service**
  (start/stop/restart), **wait**, **reboot**, **scan**, **embedded package**
- **Registry**: set or delete a value, or delete a key, without a script – typed (string, DWORD, QWORD, multi-string,
  binary), in the 64- or 32-bit view, and for `HKCU` in the settings of the logged-on user
- **Windows feature**: turn optional features on or off (DISM); a pending restart is reported
- **Copy from a share**: very large payloads are copied from a share or a path on the computer instead of passing
  through the server (the computer account needs read access to the share)
- **Uninstall**, **remove app** and **Windows Update** (see above)

Steps after a reboot continue automatically once the computer is back. Each step runs as Local System, in the session
of the logged-on user or as the account of chosen credentials ([run context](#run-context)), and can retry with a pause (automatically when another installation
is running), check the free disk space first, and close named programs – optionally after a notice to the user.

![Registry step](docs/screenshots/en/step-registry.png)

A package is "in progress" until an administrator **approves** it; operators and schedules deploy only approved
packages, and every change to steps, detection or files withdraws the approval.

### Detection, prerequisites and user notice

![Detection, prerequisites and user notice](docs/screenshots/en/package-sections.png)

- **Detection**: how to recognise that the package is already installed (program name with minimum version, MSI
  product code, file or registry key). Such computers are skipped and reported as "already installed"; optionally the
  same check runs again after the last step, so a setup that reports success without installing fails.
- **Prerequisites**: the packages this one needs ("requires the .NET runtime"). They run before its steps, each only
  where its own detection does not already find it, and must be detectable afterwards if that package asks for
  verification.
- **User notice with postponement**: the logged-on user is asked before the package starts and may postpone a
  configurable number of times (default: three times by 60 minutes); after that only a notice appears and the
  installation starts. Without an answer it starts after five minutes, without a logged-on user at once. Works via
  SMB + service and agent, not over WinRM.

### Ready-made packages

![Package library](docs/screenshots/en/library.png)

The [package library](#package-library) offers packages of common programs, generated daily from the winget manifests:
import with one click, new versions adopted automatically, and a dynamic "… outdated" collection that follows along –
so a schedule "Chrome to *Chrome outdated*" keeps every computer current.

### Importing from PDQ Deploy

![PDQ import: preview with installed check](docs/screenshots/en/pdq-import.png)

Existing PDQ Deploy packages are taken over with their steps, conditions and folders instead of being rebuilt by hand.
The source is the newest backup straight from the PDQ server, an XML export or a copy of the database. The preview
shows which packages are still installed on the computers and suggests matching packages from the package library.
Details under [PDQ Deploy import](#pdq-deploy-import).

### Deploying a package

![Deploy dialog](docs/screenshots/en/deploy-dialog.png)

A deployment targets computers or a collection and runs in parallel. Options:

- **Rescan** afterwards, **retry offline computers** once they answer (up to three days). A computer whose agent
  takes the job counts as online while the agent reports in – it needs no open ports, e.g. in the home office over VPN
- **Wake-on-LAN**: wake computers that are switched off and run them once they answer; *Wake* on the computer page
  does the same by hand ([details](#wake-on-lan))
- **Only within the maintenance window**
- **Limits**: stop starting further computers after a number or a rate of failures, and limit how many computers run
  at once – a broken package does not reach every computer
- **Pilot group** (see next section)

![Deployment](docs/screenshots/en/deployment.png)

The list shows who started each deployment: a user, an API token or a schedule. The deployment page shows the status per
computer live, with the output of every step; it can be cancelled, and failed computers can be retried. Computers that wait – offline, outside their maintenance window, rebooting or
postponed by the user – show why. Cancelling stops the running step on the computer, with or without agent. A computer
that no longer answers the cancellation (for example because it restarted in the middle of the job) is ended after half a
minute at most anyway and marked as cancelled, so a hanging deployment never blocks a server update. Agentless jobs over SMB also give up on their own once the step time limits plus ten minutes have passed
without a result.

### Pilot group first

![Phased rollout](docs/screenshots/en/deployment-pilot.png)

A deployment or schedule can name a pilot group. Its computers run first; the others follow after a wait – or not at
all if too many of the pilot group failed. *Start the remaining computers now* skips the wait. Details under
[Phased rollout](#phased-rollout).

### Schedules and required deployments

![Schedules](docs/screenshots/en/schedules.png)

Schedules scan, deploy a package to a collection or mail a report: daily, weekly, monthly (a day of the month or e.g.
"three days after the second Tuesday"), at fixed intervals or once, optionally with an end date. A run missed while the
server was off is caught up within a day or skipped. **Required deployments** keep a collection supplied: every member
gets the package once, computers that join later follow automatically, and the schedule shows how many members already
have it.

![Edit schedule](docs/screenshots/en/schedule-edit.png)

### Remote command and remote access

![Remote command](docs/screenshots/en/run.png)

A command (cmd or PowerShell) runs on several computers at once, as Local System, as the account of the credentials or
as the logged-on user, with live output per computer. The computers are ticked in a searchable list or taken over from a
collection; a selection in the computer list comes along. It reaches the computers with the credentials set on each of
them, or with any stored ones chosen for this run ([as the credentials user](#account-for-agentless-access)). Per
computer the *Remote access* menu offers Remote Assistance, shadowing a session, Remote Desktop and TeamViewer/AnyDesk
([details](#remote-access)).

### Event logs

![Event logs of a computer](docs/screenshots/en/computer-events.png)

On the computer page, operators read the Windows event logs on request (tab *Events*): System and Application by
default, also Setup, the Security log (administrators only) or any channel such as
`Microsoft-Windows-PowerShell/Operational`, filtered by level, period, source, event ID and text. The runner reads them
on the computer, over SMB, WinRM or the agent like every job, so no extra firewall rule is needed, and nothing is stored.
The result is filtered and searched without a new query: levels as chips with their counts, a search over source, ID
and text, sortable columns, and a click on a row shows the whole message.

![Event logs of a deployment](docs/screenshots/en/deployment-events.png)

On a deployment, the tab *Events* reads the target computers for the time of their installation, from 5 to 60 minutes
before until as long after, each by its own clock. A timeline counts the events from the start of the installation;
the target computers above it show their errors and warnings and filter with a click, and one selected computer shows
its steps on the timeline. Each target computer also links to its own events during the installation. The API
(`POST /api/computers/<id>/events`) and the MCP tool `query_event_log` (also with a deployment) run the same query, for
questions like "which errors did deployment 39 leave in the event logs".

### Log files

![Log files of a computer](docs/screenshots/en/computer-logs.png)

Third-party software often logs to its own files. *Log sources* say which: a name, paths with environment variables, `*`
in any part, `{User}` for every user profile and `{IisLogDirs}` for the log folders of the IIS sites, and for which
computers they apply (all, with a software, with a service, a collection or certain computers). Standard sources come
with Inventory and apply by themselves as soon as the scan finds the matching service: IIS (also moved log folders from
`applicationHost.config`), SQL Server, DHCP server, NPS (accounting log files, rejected requests as errors), Intune Management Extension, ConfigMgr client, Microsoft Defender and
the Inventory agent, plus the Windows Installer, servicing (CBS, DISM) and SetupAPI logs on every computer. Administrators
add their own under *Log sources*, test them on a computer, and switch standard ones off.

On the computer page the tab *Log files* lists the files of all sources that apply, with size, age and the error lines
in their end; a click shows the end, the start or all of a file, filtered by text or `/regex/`, errors only or with
warnings, with context lines, and on request following the file. The runner reads on the computer over SMB, WinRM or the
agent, also files another program is writing, recognises UTF-16 (MSI logs) and reads only files that match the paths of
the source; nothing is stored, every read is in the audit log. Viewers and operators read only the files of sources;
administrators can also open a free path.

![Searching log files](docs/screenshots/en/log-search.png)

*Search log files* searches one source on up to 50 computers at once – the members of a collection, the target
computers of a deployment (only files changed since its installation) or chosen ones – and groups equal lines across the
computers with numbers, paths and quoted text blanked out. The API (`/api/log-sources`, `/api/computers/<id>/logs`,
`/api/logs/search`) and the MCP tools `list_logs`, `read_log` and `search_logs` do the same, for questions like "why does
the app report errors since the update – look into its logs". AI assistants read only the files of sources, even with an
administrator token.

### Saved reports

![Report](docs/screenshots/en/report.png)

Saved lists of computers, software, pending updates, deployments or changes – limited to a collection, with chosen
columns and order; shown in the browser, as CSV, Excel or PDF, or sent by e-mail on a schedule. Eleven ready-made examples
(hardware, security status, patch status, asset list …) serve as they are or as templates ([details](#reports)).

### Alerts and notification channels

![Notifications](docs/screenshots/en/notifications.png)

Channels for e-mail (SMTP with STARTTLS/TLS, optional sign-in with stored credentials) and webhooks (Microsoft Teams,
Slack or plain JSON), each with a test button. E-mails come designed – a header in the colour of the severity, the
affected computers as a table with links, buttons – or as plain text for ticket systems; Teams gets a card with the
same content. **Alert rules** send a message when a computer enters a collection, a collection or the scan errors
reach a number, a deployment finishes with failures, a computer or network device is added, a licence is exceeded, a
deployment waits for approval, the HTTPS certificate expires, or a schedule, the directory synchronization, the
backup, the server update or a plugin job fails – with a pause per rule and a choice of channels. **Checks** look at
every computer – a drive almost full, a disk reporting errors, antivirus or firewall off, the system drive not
encrypted, updates or a restart pending for days, not seen or not scanned for a while, a worn battery, a warranty
ending, an automatic service not running – and at the network – a device no longer found, printer supplies running low, a subnet almost full, a
virtualization host not connected –, report each problem once, remind of it on request and report when it is
resolved, right away or in one summary a day; the tab *Open problems* shows what they find right now
([details](#notifications)).

### Licence counting

![Licences](docs/screenshots/en/licenses.png)

Record how many licences you own per product; the inventory counts the computers the software is installed on and
shows what is missing or free, with cost and expiry date. An alert rule reports exceeded licences.

### Microsoft licensing

The page *Microsoft licensing* estimates the Microsoft licences the inventory needs and compares them with the stock you
record – an estimate according to versioned rules (`rules/microsoft/*.json`), not a statement for an audit.

- **Windows Server** is calculated per physical host – Hyper-V hosts from the scan, ESXi hosts from the vCenter (see
  [Virtualization](#virtualization-and-vcenter)) and physical Windows servers: physical cores with the minimums (8 per
  processor, 16 per server, 2-core packs), then *Standard* (all cores again for every two Windows Server VMs),
  *Datacenter* (unlimited VMs) and, with active Software Assurance or a subscription, *per VM* (at least 8 cores per
  VM). A running VM counts as a Windows Server VM unless its operating system is known to be another one – from its own
  inventory, otherwise from VMware Tools, the Xen guest agent or the Hyper-V integration services. The cheapest allowed
  variant is chosen, using your prices per pack or the list price from the rules file; the others stay visible per host.
- **Clusters**: core licences may move to another host only every 90 days, VMs at any time. Where the VMs of a cluster
  move (live migration, vMotion, DRS, HA), every host is licensed for all VMs of the cluster, or – with SA – every VM
  per VM, whose licence moves with it; the whole cluster is licensed one way, since mixed a moved VM would not be
  covered. Where live migration is off or not licensed and VMs are moved only rarely by hand, each host counts only its
  own VMs. vSphere DRS or HA switched on (read from the vCenter, the XCP-ng pool or Xen Orchestra) means the VMs move;
  otherwise the default applies, and every cluster can be set on the Windows Server tab. SQL Server follows the same
  idea: with SA the licences move with the VMs (License Mobility), without SA every host needs them for all SQL VMs of
  the cluster. The page links the Microsoft licensing guides and Product Terms the rules are based on.
- **Stock** is recorded by hand or imported as CSV (`Product;Quantity;Version;SA until;Contract;Notes`); products are the
  keys from the rules file. Need, stock and difference per product show at a glance; CSV, PDF and `GET /api/licensing`
  export them.
- **Versions count**: a licence covers its version and older ones (downgrade rights), never a newer one. Each host needs
  the highest Windows Server version running on it – host and VMs, in a cluster whose VMs move all VMs of the cluster;
  SQL Server likewise the highest instance version. With Software Assurance a licence also covers every version released
  until the SA ends, and keeps that right afterwards. Need, stock and what is missing are shown per version (e.g. enough
  cores for 2022, but not for 2025). Stock without a version covers every version, with a hint; an unknown version on a
  server counts as the newest and is listed as a gap.
- **Data gaps** – virtual machines without a known host, hosts without processor data, expired Software Assurance – are
  listed instead of being estimated.
- **SQL Server** is calculated from the instances found by the scan, highest edition per server or VM: physical servers
  per core (all cores, at least 4 per processor); VMs per VM (vCPUs, at least 4 – from SQL Server 2022 only with SA or a
  subscription) or by licensing the whole host in the VMs' edition (as many VMs as core licences, with Enterprise and SA
  any number). Developer, Express and Evaluation cost nothing; Developer and Evaluation in use are listed because they
  must not run in production. Standard server + CAL is shown as a hint.
- Every host and SQL server shows **how it is calculated**, step by step with the numbers used, the variants with their
  cost, and from how many VMs Datacenter (Windows Server) or the whole host (SQL Server) pays off at your prices. The tab
  *How it is calculated* explains the rules and shows the thresholds and an example host.
- CALs and Windows clients follow; their stock can already be recorded.

### Audit trail

![Audit log](docs/screenshots/en/audit.png)

Sign-ins, commands, deployments and every change with user, role and source (web interface, API, API token); filters,
CSV export and a retention period ([details](#audit-log)). Also on board: CSV export of the computer list, a daily
backup and a REST API with interactive documentation ([API](#api)).

## How access works

On the target computer the same small **runner** (`InventoryRunner.exe`, .NET Framework 4.8) always executes a job.
Computers without .NET Framework 4.8 (Windows Server 2012 to 2016, early Windows 10 releases) get the same runner as one
self-contained .NET 10 file instead (about 40 MB, copied once per runner version); the server picks it by itself.
Windows 7 and Server 2008 R2 only run the small runner: **Computers → Install .NET Framework 4.8** installs it there
with Microsoft's offline installer – without a runner, over ADMIN$ and the Service Control Manager. The server downloads
the installer once (signature checked) into the `netfx` folder of its data directory; without internet access, copy
`ndp48-x86-x64-allos-enu.exe` there yourself. A restart is usually needed and is not triggered by Inventory.
How it gets there is decided by the transport – configurable globally and per computer:

| Transport | Prerequisite on the target | Job runs as |
|---|---|---|
| SMB + service (default) | `ADMIN$` share, port 445, account with local admin rights | Local System |
| WinRM | PowerShell remoting enabled, port 5985, PowerShell in full language mode | stored account |
| Agent (optional) | service "Inventory Agent", outbound connection to the server | Local System |

On the target computer `%SystemRoot%\Inventory` is created (SYSTEM and administrators only): the runner stays there
under `Runner\<version hash>`, job directories under `Jobs` are removed after every run. The SMB transport registers
the service `InventoryRunner` (manual start) once and starts it with the job ID for every job; the service ends when
the job is done. One job runs at a time per computer – a second one waits for the first.

**When a job cannot be delivered** (port closed, share or service not reachable), *Settings → Scanning and
reachability → Try the other transport on delivery errors* lets the server try WinRM instead of SMB and the other way
round. On a Windows computer with the agent, a job the agent did not pick up within 2 minutes (computer off, agent not
running) then goes over the default transport, as long as agentless access is allowed for all jobs – with the same name
checks as any agentless job; the deployment log says so. Never while the agent is busy with another job or once it has
taken the job, and never on Macs. The computer keeps the transport "Agent"; if every way fails, the error lists each
attempt.

To remove everything from a computer: `sc delete InventoryRunner` and delete `%SystemRoot%\Inventory`.

**Computers the DNS does not know.** The server reaches a computer by its name (or the full DNS name it knows). If the
domain's DNS does not know the name – a DMZ server, a workgroup machine, a stale or missing record – there are two ways:

- *Connection address* (computer page → *Edit*): an IP address or DNS name the server uses instead of the name, for
  the reachability check, scans, deployments, commands and remote access. It applies as entered.
- Without one, the server uses the **last known IP address** of the computer when the DNS reports the name as unknown –
  where the computer itself was last seen (see below). It counts only while the computer there answers with its own
  name: before the reachability check counts it and before any job goes there, the server asks the machine at that
  address for its name, without signing in. If another computer or nobody answers, the job is not sent, so no
  credentials go to the computer the DHCP has given the address to in the meantime; the job on the computer checks
  the name once more. The computer page shows under *Connection* which way is used.

Over an IP address Windows authenticates with NTLM instead of Kerberos: SMB + service works as long as NTLM is allowed;
WinRM by IP needs *TrustedHosts* or HTTPS on the server and is therefore not set up for you – use SMB or the agent.

**IP addresses from DHCP.** Most computers get their address from DHCP, and laptops change between the office, the
VPN and the home network. The *IP address* of a computer is therefore not what the DNS currently says, but where the
computer itself was last seen:

- the reachability check found it there – it answered with its own name;
- its agent came from there (in the home office usually an address from the VPN pool);
- a Mac reported it in its scan, or the device scan found the computer there by name.

An address that has not been confirmed for seven days is shown in grey: the DHCP may have given it to another
computer by now. The ⓘ next to the address on the computer page lists the last ten addresses with when they were
first and last seen and by what. The device scan assigns a Windows device that does not say its name to a computer
only by an address confirmed within the last day. In the IP address management, an adapter address from DHCP counts
as in use for 30 days after the scan that reported it, a fixed one as long as the computer is seen. If several agents come
from the same address within minutes – a reverse proxy or NAT in front of the server – that address counts for none
of them.

### Account for agentless access

Scans, deployments and the agent installation over SMB or WinRM connect with a stored account (*Credentials*; one is
the default, a computer can have its own). The agent needs no such account. Everything below applies to the computers
the server reaches agentlessly, not to the server itself.

A computer's own account is set with *Edit* on its page; for several computers at once, tick them in the computer list
and use *Actions → Set credentials* (empty = back to the default). The overview of a computer shows which account
applies and whether it is set on the computer or is the default.

**What the account needs on every target computer**

| Requirement | Why |
|---|---|
| Member of the local group *Administrators* (recommended) | Writing to `ADMIN$` (`%SystemRoot%\Inventory`) and creating, changing and starting the service `InventoryRunner` through the Service Control Manager; over WinRM creating the same folder and starting the runner. A narrower delegation through access lists (Service Control Manager, share, folder, WinRM session configuration) is conceivable, but it is not tested and has to cover all of these rights – local administrators is the supported setup. |
| Network logon allowed | "Access this computer from the network" must include it (default: *Administrators*), "Deny access to this computer from the network" must not – watch out for security baselines that deny *Local account and member of Administrators group*. |
| A full administrator token over the network | Domain accounts get it by default. For **local** accounts, Windows filters admin rights on network logons (UAC remote restrictions); they work only with `LocalAccountTokenFilterPolicy = 1` or as the built-in Administrator – both weaken the target, so use a domain account. |
| WinRM only: full language mode | PowerShell must not run in constrained language mode for this account on the target (AppLocker/WDAC), and the same applies to the server's service account on the server. |

It needs **no** domain-wide rights: not *Domain Admins*, no rights on the server, no interactive or Remote Desktop
logon, no logon as a service or batch job (the latter only for remote commands as the credentials user, see below).
Which identity runs a job depends on the transport:

- **SMB + service**: the server uses the account only for the network access (`LOGON32_LOGON_NEW_CREDENTIALS` – copying
  to `ADMIN$`, service control). On the target the runner runs as Local System; steps set to *logged-on user* run in
  the session of the user who is signed in there, never as this account.
- **WinRM**: PowerShell remoting logs on with the account, and the runner runs as this account in that remote session.
- **Remote command or package step as the credentials user**: the runner (as Local System, via SMB or the agent) logs the account on
  itself as a batch job, like a scheduled task: with its profile and its own network access, e.g. to shares. User name
  and password reach it encrypted with a key it creates for this job only; they never stand in the job folder or travel
  over the network in clear text. The account needs the right *Log on as a batch job*, which administrators have by
  default. Via WinRM the command runs as the account of the remote session, without access to shares.

Either way the account never logs on interactively and never shows up as primary user (accounts stored as credentials
are excluded anyway).

**What the target computers need**

| Transport | Settings |
|---|---|
| SMB + service | Inbound TCP 445 from the server (firewall group *File and Printer Sharing*), the service *Server* (`LanmanServer`) running, the administrative share `ADMIN$` present (not disabled with `AutoShareWks = 0` on clients or `AutoShareServer = 0` on Windows Server). The Service Control Manager is reached over RPC: first directly (TCP 135 and dynamic ports, firewall group *Remote Service Management*), otherwise over the named pipe on port 445 – opening 445 is enough, opening the RPC group avoids a delay. |
| WinRM | PowerShell remoting enabled (`Enable-PSRemoting` or the group policy *Allow remote server management through WinRM*), inbound TCP 5985 from the server. The server connects by name with Kerberos; for addresses or computers outside the domain the server's *TrustedHosts* would be needed, which is not set up for you. |
| Both | .NET Framework 4.8 for the small runner. Before every job the server checks the version on the computer; without 4.8 it uses the self-contained .NET 10 runner (64-bit, Windows Server 2012 or Windows 10 1607 and later), otherwise it reports the missing framework instead of starting the runner. The reachability check tries TCP 445 first and 5985 only if 445 does not answer, so "reachable" does not prove that WinRM is open. |

**Recommended setup**

1. Create a dedicated domain user, e.g. `svc-inventory-scan`, with a long random password. Do not use a personal
   account or one that other systems depend on: endpoint protection with automatic response may disable it (see
   [Endpoint protection](#endpoint-protection)).
2. Put it into a domain group, e.g. `Inventory-Clients-Admins`, and add that group to the local *Administrators* of
   the target computers by group policy (*Computer Configuration → Preferences → Control Panel Settings → Local Users
   and Groups*, action *Update*, or *Restricted Groups* / "Member of"). Link the policy only to the OUs of the computers
   that should be managed – not to domain controllers and not to the Inventory server.
3. In a second policy for the same OUs deny it what it does not need: *Deny log on locally* and *Deny log on through
   Remote Desktop Services*. Network logon stays allowed.
4. Open the firewall rules from the table above for the Inventory server only (*Remote IP address* = the server).
5. Store the account under *Credentials* as `DOMAIN\svc-inventory-scan` and make it the default. To rotate the
   password, change it in the directory and then under *Credentials* (or through the API).
6. Check with *Scan* on one computer; error messages name the cause (access denied = no local admin rights, logon
   failed = password, RPC server unreachable = firewall).

If no credential is stored at all, the server connects with its own service account. On a domain-joined server
running as Local System that is the computer account `DOMAIN\SERVER$`, which would then need the rights above; on a
server outside the domain there is no account the targets could grant rights to. In both cases store an account.

The Active Directory synchronization is separate: it reads computer accounts over LDAP with the server's service
account or the credential selected there. Reading computer objects needs no extra rights – any domain user can do it.
Wake-on-LAN, remote access (with the operator's own account from their PC) and the agent do not use this account.

### Endpoint protection

Endpoint detection products tend to rate agentless administration as lateral movement, because it looks the same on
the wire: files copied to `ADMIN$`, a service controlled remotely, PowerShell started by a service. Three things keep
the security console quiet without hiding real attacks:

1. **Prefer the agent** where alerts matter. It connects outbound and needs neither `ADMIN$` nor remote service
   control. Select the computers and choose *Install agent*; only this one installation still uses the agentless way.
   Under *Settings → Scanning and reachability → Agentless access* you can enforce that: restricted to installing the agent, or switched off
   entirely, scans, deployments and schedules no longer reach computers without an agent.
2. **A stable footprint.** The service name (`InventoryRunner`), the path (`%SystemRoot%\Inventory\Runner\`) and the
   file name (`InventoryRunner.exe`) never change, and the service is created once per computer instead of once per
   job. The first job on a computer and the first one after a server update (new runner) can still raise an alert.
3. **A narrow allow rule** in your product, scoped to all of: the Inventory server as the source device, the folder
   `%SystemRoot%\Inventory\` and the service name `InventoryRunner`. In Microsoft Defender for Endpoint that is an
   alert suppression rule created from one of the alerts, with these conditions. Do not suppress remote service
   creation in general and do not exclude the folder from antivirus scanning – package files land there.

Products with an automatic response go further than alerting: they can disable the account used for the access and
isolate the computers involved. Until an allow rule is in place, do not run agentless jobs with an account that other
systems depend on, and try the tool on a few computers first.

[docs/defender.md](docs/defender.md) has the steps for Microsoft Defender for Endpoint: what the alerts mean, a
PowerShell script that allows the runner file by its hash (shown under *Settings*), and how to tune the behaviour
alerts in the portal.

Releases built with a release certificate are signed with the project's self-signed certificate (see
[Updating](#updating)); earlier ones are unsigned. A rule by certificate only works once your computers trust that
certificate; until then allow the runner by its hash.
PowerShell steps run as
`powershell.exe -ExecutionPolicy Bypass -File <script in the job directory>`; rules that flag the bypass switch will
keep reporting them.

### Agent

For computers the server cannot reach directly (notebooks on the road, other networks, no SMB/WinRM path) the same
runner is available as a permanent Windows service. It only ever talks *to* the server – the server never connects to
the agent.

A job's result is not lost when the server is unreachable at that moment: the agent keeps it and delivers it as soon
as the server answers again, for up to seven days. If the server was restarted while the job ran, the deployment shows
the computer as failed ("the server was stopped during execution") until the result arrives and replaces that.

A package with a **reboot** in the middle does not depend on the server either: the agent keeps the remaining steps and
their files, and continues by itself once the computer has restarted – also on a notebook that comes back without a
connection to the server. The deployment shows "Restarting – the agent continues …" until the result arrives. If the
deployment is cancelled in the meantime, a continuation that already ran is not undone; its result is discarded.

**How it works**

| | |
|---|---|
| Service | `InventoryAgent` ("Inventory Agent"), runs as **Local System**, start type Automatic, recovery: restart after 5 s / 60 s / 5 min |
| Files | `%ProgramFiles%\Inventory Agent` – the runner (`InventoryRunner.exe`, .NET Framework 4.8 or the self-contained .NET 10 file, whichever installed it), `agent.json` (server URL + enrollment secret), `agent.key` (the agent's own key), `agent.version` (hash of the installed runner files), `agent.log`; the folder is readable by SYSTEM and administrators only |
| Enrollment | On first start the agent sends the enrollment secret and its host name to `POST /api/agent/enroll`. The server checks the secret, creates the computer if unknown (matching by short name, so an entry under its FQDN is reused), generates a random 256-bit key, stores only its SHA-256 hash and returns the key once. The agent keeps it in `agent.key` and never sends the secret again. |
| Authentication | Every further request carries the header `X-Agent-Key: <key>`. The server looks the hash up; a key it does not know (computer deleted, "Agent" removed) returns 401, the agent deletes `agent.key` and enrolls again with the secret. |
| Polling | `POST /api/agent/poll` is a long poll: the server holds the request for up to 50 s and answers `204` if no job came in; the agent asks again immediately. A job is therefore picked up within a second, with one open HTTP request per computer instead of a steady stream. Every poll updates "last contact"; the UI shows the agent as connected while the last contact is less than 5 minutes old. With each poll the agent names the jobs it has (running, or with a result not yet delivered): a job the server handed out that is missing there and the agent never reported on did not reach it (the answer got lost, for example while the VPN reconnected), so it waits for the agent again instead of running into its time limit. |
| Running a job | The job manifest arrives with the poll answer; package files are fetched one by one (`GET /api/agent/jobs/{id}/files/{n}`) into a per-job folder below the agent folder. The same `JobExecutor` as in agentless mode runs the steps as Local System (or in the logged-on user's session for steps configured that way). Progress lines are posted every second (`POST …/progress`), and at least every 15 s even when a step prints nothing, so the server knows the agent is still at work and "last contact" stays current; a step as the credentials user gets user name and password once per job, encrypted with the runner's key (`POST …/secret`); the result comes at the end (`POST …/result`, up to 64 MB for large scans), then the job folder is deleted. |
| Timeouts | The agent runs one changing job at a time (installing, uninstalling, commands, scripts …) and next to it one read-only job – a scan, a log file or event log query or a wake-up – so these do not wait for a long installation. A job that restarts the computer or removes the agent runs alone: it starts once the read-only job is done, and nothing runs next to it; once it has scheduled the restart, the agent takes no new job until the computer has restarted (at most 5 minutes past the restart delay). If no agent picks up a job within 2 minutes the server marks the target as unreachable (deployments with "retry offline" try again later) – or, with the transport fallback switched on, delivers it over SMB or WinRM (see [How access works](#how-access-works)). While the agent is busy with another job of the same kind and keeps reporting on it, a new job waits instead (the deployment log shows "Waiting: the agent is busy with another job …"); the 2 minutes count from the end of that job. If the other job runs past its own time limit, the new one fails as "agent busy". Read-only jobs wait only the usual 2 minutes for another read-only job and then fail as "agent busy" – the next scan catches up. An agent of an older version runs one job at a time until it has updated itself, which it does as soon as it is idle. While a job runs, the server waits for the sum of the step timeouts plus a margin. If a download goes silent (a VPN that drops, for example), the agent asks again after a minute and continues where it stopped; it gives up once nothing has arrived for about 10 minutes. The rest of a job after a restart counts as a running job, too: the agent reports on it, and other jobs wait for it. |
| Cancelling | A cancelled job reaches the agent with its next report on the job (within 15 s, also while it downloads the package files): it stops the running step, skips the rest and delivers its result, which shows how far the job got. A job the agent has not picked up yet is withdrawn and never starts. Without an answer within 30 s (agent gone, or one that has not updated itself yet and ignores the cancel), the computer is marked as cancelled anyway. |
| Self-update | The poll request contains the hash of the installed runner files. If the server ships a different runner (after a server update), the answer is an update offer instead of a job: the agent downloads all files into a staging folder first, then swaps them (running files are renamed to `*.old`, cleaned up on the next start), writes the new hash and exits with code 3 – the service recovery restarts it with the new files within seconds. Queued jobs wait meanwhile. |
| Errors | On any error (server unreachable, invalid answer) the agent logs to `agent.log` and retries after 30 s, indefinitely; the same error is logged at most once an hour. `agent.log` starts over at 1 MB, the previous one stays as `agent.log.1`. |

**What the communication needs**

- **Direction and ports:** outbound only, from the client to the server address configured under *Settings → Agents*
  (e.g. `https://inventory.example.local:5100`). No inbound port, no firewall rule and no SMB/WinRM on the client. The
  server's port (default 5100) must be reachable from the client networks (firewall rule on the server; the setup can
  create it).
- **HTTPS:** over this channel the agent receives commands it executes as Local System. When the server offers HTTPS
  (see [HTTPS](#https)), every agent switches by itself: the answer to its next request carries the HTTPS address and
  a pin of the server certificate (SHA-256 of its key). The agent tries the address with its key; if that works, it
  stores address and pin in `agent.json` (`secureUrl`, `certificatePins`) and connects there. It accepts the
  certificate if the system trusts it (Windows certificate store, macOS system keychain) or if the key matches the
  pin – so the self-signed certificate works without distributing it. There is no "accept any certificate" switch.
  Once an agent has HTTPS, its key no longer goes out unencrypted: outside the company network (VPN not connected yet)
  someone else may answer at the installed address. If the HTTPS address fails three times in a row, the agent only
  asks the installed `http://` address – without its key – for the current HTTPS address, and switches only if that
  address is on the same host and its certificate matches the pin the agent already has or is trusted by the system
  (pins offered over HTTP do not count). It never polls, enrolls or updates over HTTP again. A new port is found that
  way; an address that did not work is tried again after an hour at the earliest. A renewed self-signed certificate
  keeps its key and pin; a certificate with a new key the system does not trust (for example from an internal CA on
  Macs without its root) cuts the agents off until they are reinstalled. An `https://` agent address under *Settings*
  is checked like the learned one and stays a full fallback. Switching HTTPS off again cuts off the agents that already
  use it until they are reinstalled: an unencrypted answer cannot send them back to HTTP. New installations (setup, install scripts, Mac
  package, agentless install job) get the HTTPS address and the pin right away. *Settings → HTTPS*
  shows how many agents already connect over HTTPS, the computer details show it per computer. TLS 1.2 is enforced
  on Windows.
- **Proxy:** the agent runs as Local System and uses the WinHTTP proxy settings of the machine (`netsh winhttp set
  proxy …`), not a user's browser proxy. A direct route to the server is simplest.
- **Name resolution:** the client must resolve the host name in the server address (DNS or `hosts`). The server does
  not need to resolve the client at all.
- **Enrollment secret:** shown under *Settings → Agents*; it is written into `agent.json` by the installation job.
  *Renew secret* invalidates it for new enrollments only – already enrolled agents keep working with their keys.
  Treat `agent.json` and `agent.key` like a password; they are the reason the agent folder is locked down.
- **The agent interface ignores the user sign-in** (Windows/OIDC/API tokens): `/api/agent/*` authenticates with the
  key alone and is the only part of the API that does.

**Setup**

1. Under *Settings → Agents* enter the address under which the computers reach the server (HTTPS recommended) and
   save.
2. Under *Computers* select the targets and choose *Actions → Install agent*. The installation itself runs agentless
   (SMB or WinRM) and copies the runner, writes `agent.json` and `agent.version`, creates and starts the service.
   **Without an agentless path:** *Settings → Agents → Download agent setup* gives a ZIP with the runner, its
   configuration and `Install-Agent.cmd`. Unpack it to a share and run `Install-Agent.cmd` as a computer startup
   script of a group policy, or through an existing software distribution (as administrator or Local System). On a
   computer that already has the agent the script returns at once – the agent updates itself from the server –, so
   it can stay assigned; `Install-Agent.cmd --force` reinstalls. The ZIP contains the enrollment secret: make the
   share readable only for the computers that need it (e.g. *Domain Computers*), and renew the secret under
   *Settings* if it got into the wrong hands.
   **From the new computer itself:** under *Settings → Agents → Download page without sign-in* an administrator
   opens the page `<server address>/agent` for an hour, a day, a week or permanently. Opened in the browser of a new
   computer it offers the setup, already configured for this server, and a one-line command for an elevated
   PowerShell (`irm <server address>/agent/install.ps1 | iex`) that downloads, unpacks and installs it. Nobody has to
   sign in. While the page is open, everyone who can reach the server can fetch the setup with the enrollment secret
   and register a computer – also under the name of an existing one, which would then receive that computer's jobs.
   So: open it only as long as needed, or restrict the server port by firewall to the networks that need it; every
   download is written to the audit log with the address it came from, as is every enrollment. Closed, the page
   answers 404.
3. As soon as the service has enrolled, the computer switches to transport "Agent" (visible as a green "Agent" chip).
   Per computer the transport can be set back to SMB or WinRM; the agent keeps polling regardless.

**Removing an agent:** *Remove agent* in *Edit computer*, or *Actions → Remove agent* for several computers (Windows
and Mac). The agent reports back first, stops fetching jobs and then uninstalls itself (on Windows from a copy of the
runner outside its folder, on a Mac by unloading its LaunchDaemon); the server forgets its key and resets the transport.
If the job fails, nothing is forgotten. By hand: run `InventoryRunner.exe --uninstall-agent` from a copy outside the agent
folder (e.g. the setup share), or stop and delete the service (`sc stop InventoryAgent`, `sc delete InventoryAgent`,
delete the folder), then choose *Forget agent* – that only drops the key on the server; a still-running agent would
simply enroll again with the secret.

Agents update themselves after a server update (see above); nothing has to be redeployed.

**Troubleshooting:** `agent.log` in the agent folder shows enrollment, errors and updates. Running
`InventoryRunner.exe --agent-console` there (as administrator, with the service stopped) prints the same loop to the
console. The server's audit log records every enrollment with host name, version and source address.

### Macs

Macs are inventoried by a small agent for macOS (Apple Silicon and Intel, one self-contained file without .NET on the
Mac). Like the Windows agent it only ever connects *to* the server and updates itself after a server update.

**What is collected:** model (with the sales name on Apple Silicon), serial number, chip or processor, memory, macOS
version and build, last boot, logged-on user, IP address of the default route, programs in `/Applications` and the users'
`~/Applications` (with version, developer from the signature, date, **origin** – Apple, App Store, identified or unknown
developer – and **architecture**, e.g. *Intel only (Rosetta)*), **installer packages** (`.pkg` receipts without Apple's,
updates of one package shown once) and **Homebrew** formulae and casks (tab *Packages*), volumes, network adapters,
graphics, displays, SSD, battery, printers, local users (with last login and password age) and administrators, and the
security settings **FileVault**, **firewall** (and stealth mode), **Gatekeeper**, **System Integrity Protection** and the
automatic update check.

**macOS support:** the overview of a Mac shows the last macOS version its model gets (Intel Macs end with macOS 26 at the
latest; Apple Silicon gets the current one), whether an upgrade is possible, and whether its installed version still gets
security updates. The latter is an estimate from Apple's usual practice (the current version and the two before it), not
a promise. Collections can use *macOS without security updates*, *Mac with Intel-only apps (Rosetta)* and *Mac with apps
from unknown developers*; reports have matching columns. Changes appear in the history like on Windows; the
platform can be used in collections ("Platform = macOS") and reports.

**Not yet for Macs:** commands, packages and deployments, macOS updates and remote access. Inventory skips Macs in these
actions with a note, and the server refuses such jobs for Macs.

**Installation** – the install script or the installer package puts the agent for the Mac's architecture into
`/Library/Application Support/Inventory Agent` (readable by root only) and starts it as the LaunchDaemon
`inventory.agent`:

- **By hand:** open the download page (*Settings → Agents → Download page without sign-in*) and run the command shown
  there in Terminal: `curl -fsSL <server address>/agent/macos/install.sh | sudo bash`. `sudo` needs an account with
  administrator rights on the Mac; a standard user cannot install the agent this way.
- **By MDM:** *Settings → Agents → Download macOS install script* and assign it as a shell script (Intune: *Devices →
  macOS → Scripts*, run as root; Jamf: a policy with the script). The script contains the enrollment secret and fetches
  the agent with it, so the download page does not have to be open. The Mac has to reach the server while the script
  runs.
- **By MDM, also for Macs outside the office:** *Settings → Agents → Download macOS package (.pkg)*. The package brings
  the agent for Apple Silicon and Intel along and installs without a connection to the server; the agent enrolls as soon
  as the Mac reaches the server (office, VPN) and retries every 30 seconds until then. Intune: *Apps → macOS → macOS app
  (PKG)*, *Ignore app version* = Yes (the agent updates itself); Jamf: a policy with the package. The package is not
  signed: it is meant for MDM, which installs it with `installer`; Gatekeeper blocks it on a double-click. It contains
  the enrollment secret – renewing the secret locks out Macs that received the package but have not enrolled yet.
- **Removing:** *Remove agent* in *Edit computer* or as an action for several computers; by hand the same script with
  `--uninstall` (e.g. `curl … | sudo bash -s -- --uninstall`), then *Forget agent* in *Edit computer*. Both also remove
  the package receipt; if the Mac is still assigned the package as *Required* in Intune, Intune installs it again, so
  remove the assignment first.

A Mac enrolls under its local host name (`scutil --get LocalHostName`, e.g. `Maxs-MacBook-Pro`) and is found again by its
serial number, also after a rename. It never takes over the entry of a Windows computer with the same name; such an
enrollment is refused and written to the audit log. Over HTTPS the Mac agent trusts the server certificate by its pin
like the Windows agent; only the install script (`curl`) needs a certificate the Mac trusts – with the self-signed
certificate, keep the agent address on `http://`, the agent switches afterwards. `agent.log` in the agent folder shows what the
agent does; `sudo "/Library/Application Support/Inventory Agent/inventory-agent" --collect` prints the inventory without
sending it.

### Remote access

The computer list and the detail page have a *Remote access* menu:

| Method | What is started | Prerequisite on the computers |
|---|---|---|
| Offer Remote Assistance | `msra.exe /offerRA <computer>` | policy "Configure Offer Remote Assistance", firewall group "Remote Assistance" |
| Shadow session | `mstsc.exe /v:<computer> /shadow:<session> /control`; the session number comes from the last scan | policy "Set rules for remote control of Remote Desktop Services user sessions", firewall rules "Remote Desktop – Shadow" |
| Remote Desktop | `mstsc.exe /v:<computer>` | Remote Desktop enabled |
| TeamViewer / AnyDesk | the program via its own link with the device ID captured during the scan | program installed on both sides |

For the first three to start with one click, the admin PC needs the **launcher** once (`InventoryLauncher.exe`, a few
kilobytes): download it from the menu under "Set up the launcher", put it in a fixed place and double-click it once. It
registers itself for the user account as the handler for `inventory://` links (no admin rights). For several admin PCs
there is "Install remote access launcher" under *Computers → Actions* (into `%ProgramFiles%\Inventory Launcher`, for
all users). The launcher accepts only these three actions, validates computer name and session number and starts
nothing but `msra.exe` and `mstsc.exe` from System32 – other websites cannot trigger anything else through the link.

Without the launcher the same dialog shows the commands to copy and offers Remote Desktop as an `.rdp` file.

Every call is logged. If a different computer responds under the listed name, the menu warns.

### Active Directory

The synchronization (*Settings → Active Directory*) creates computers from computer accounts and reconciles existing ones:

- **DNS name**: every run stores the full DNS name (`dNSHostName`) of the account. Scans, the reachability check,
  deployments and remote access connect to that name – `pc-01.corp.example` – even though the entry is listed as
  `pc-01`; it also resolves where short names do not, e.g. over VPN or from the home office. Without the directory,
  the name comes from the agent (at enrollment) or from the first scan of a domain member. An entry that was entered
  as a DNS name or an address is used as entered, and a DNS name whose host part does not match the computer is
  ignored. The computer page shows the name in use as "DNS name".
- **Exclude disabled computer accounts** (default: on): disabled accounts are not created; if an existing computer is
  disabled in the directory, it counts as no longer found.
- **Exclusions**: one rule per line – an organizational unit (`OU=Test,OU=Clients,DC=corp,DC=example`, including all
  units below it) or a name pattern with `*` and `?` (`KIOSK-*`). Matching accounts are treated like disabled ones:
  they are not created, and computers already in the list count as no longer found. The preview shows how many accounts
  the rules exclude.
- **Presumably decommissioned**: computers whose account has not signed in to the domain for a set period (default 90
  days, at least 30 because the directory replicates the last logon only about every two weeks; 0 = off) and that the
  inventory has not seen in that time either – not online, no scan, no agent message – are marked: a chip in the
  computer list, the view *Presumably decommissioned*, a tile on the overview, a note on the computer page, a rule
  field for collections and a report column. Nothing is deleted; the mark disappears as soon as the computer answers.
- **Directory facts**: every run also stores the organizational unit, the groups the computer account is a direct
  member of, its description and its last logon to the domain (the directory only replicates that value about every
  two weeks). They appear on the computer page and in the CSV export and can be used as collection rules, e.g.
  "AD organizational unit contains Laptops" or "AD group equals Pilot-Updates".
- **Computers no longer found** are marked "not in AD" (filter in the computer list, rule field for dynamic
  collections). Optionally the synchronization deletes them after they have been missing continuously for a
  configurable grace period – including inventory data and history.
- Manually added computers the directory never knew remain untouched. If the directory returns no accounts at all or
  conspicuously many computers would be deleted at once, the run changes or deletes nothing and reports it.

### Phased rollout

Under *Pilot group*, a deployment or schedule takes a collection, a wait in hours and the share of failures that is
still acceptable. Of the chosen targets, the members of that collection run first; the others show "waiting for
pilot group".

- **Release:** once the last computer of the pilot group has finished and the wait is over, the others start by
  themselves. Deadlines for offline computers and maintenance windows begin anew for them.
- **Stop:** if more of the pilot group failed than allowed, the deployment stops as soon as the pilot group is
  finished; the others are cancelled with that reason. An alert rule "A deployment finishes with failures" reports it.
- **Offline pilots:** the pilot group counts as finished only when none of its computers is waiting any more. One
  that stays off counts as failed when its deadline expires (three days, eight with maintenance windows) – so keep
  computers in the pilot group that are reliably on.
- **By hand:** the deployment page shows the state and offers "Start the remaining computers now", regardless of
  wait and failures; "Cancel" drops them.

If none or all of the targets belong to the pilot group, everything starts at once. A schedule whose pilot
collection was deleted does not run and reports the error, instead of deploying to everyone. Required deployments
(trigger "required for every member") do not stage. There are two stages, not more.

### Wake-on-LAN

With the option "Wake computers that are switched off", a deployment or schedule sends a magic packet to every
target that does not answer and tries it again about two minutes later, then with every regular retry (for up to
three days). A computer that stays off is woken again at most once an hour, and only while its maintenance window
is open if the deployment respects windows.

The packet goes to UDP port 9: as a broadcast into every network the server is connected to, to the broadcast
address of the computer's last known subnet and to its last known address. The MAC addresses come from the last
scan (all adapters that had an address); *Edit* on the computer page takes a fixed one, for a computer that has
never been scanned or wakes through another adapter.

**Other subnets.** A broadcast of the server usually ends at the router. The server therefore also asks computers
with an agent to send the packet in their own network: up to two per target, chosen from the agents that reported
within the last three minutes and have an address in the subnet where the target was last seen. So waking works in
every subnet in which at least one computer with an agent is switched on – a server, or a PC that stays on, is
enough. If the *relevant networks* are set on the network map, addresses outside them do not count as places where a
computer was seen: a laptop last scanned at home is not woken through the agent of a colleague whose router at home
hands out the same network. An agent that is busy with a job for more than a minute does not send; the request then lapses instead of
waking the computer later. Nothing has to be configured.

What has to be true outside Inventory:

- Wake-on-LAN is enabled in the firmware and in the adapter's driver settings. With Windows fast startup switched
  on, many devices wake from sleep or hibernate only, not after a shutdown.
- The computer is on a cable. Laptops on Wi-Fi or on battery rarely wake.
- In a subnet without a running agent, computers only receive the packet of the server if the router forwards
  directed broadcasts for that subnet (off by default on most routers), or while the router still has the
  computer's address in its ARP table. The subnet mask is known after a scan with the current runner; until then
  /24 is assumed.

Sending is not a confirmation: Wake-on-LAN has no answer. Whether the computer started shows in the reachability
check.

### Package library

The action `.github/workflows/catalog.yml` reads the manifests of the programs listed in `catalog/apps.txt` from the
[winget repository](https://github.com/microsoft/winget-pkgs) every day and writes `catalog.json` to the `catalog`
branch: per program the current version, the vendor's download address, SHA-256 and silent parameters. The server
loads this file (`Inventory:Catalog:Url`), shows it under *Package library* and downloads the setup directly from the
vendor on import; if the checksum does not match, nothing is adopted.

`catalog/apps.txt` is the base selection of common programs that install for all users. In addition the action
generates `winget.json`, a search index over the whole winget repository with all programs that have an unattended
MSI or EXE installer (`Inventory:Catalog:IndexUrl`). The library's search shows matches from it under "More results
from winget"; they can be imported and kept up to date the same way. These entries are taken unchanged from the
manifests – test on a single computer before deploying. Setups that only install into the user profile get the
context "logged-on user" on import.

Older versions: the import dialog offers all versions the winget repository still lists (at most the 60 newest per
program, `Inventory:Catalog:VersionsUrl`). An older version is created as a separate package "Name Version" that is
never updated automatically and can exist next to the current package. If the vendor removes an old setup from the
server, the download fails.

- More programs in the base selection: add the winget ID to `catalog/apps.txt`.
- Own catalog: point `Inventory:Catalog:Url` to your own file or address (same format).
- Keep programs up to date automatically: have the "… outdated" collection created on import and set up a schedule
  that regularly deploys the package to this collection.

### PDQ Deploy import

*Packages › Import from PDQ* opens the import. The flow: choose the source, *Preview*, select packages, resolve name
conflicts, *Import*. The preview shows the packages as a tree by PDQ folder, with the number of steps and warnings for
everything that cannot be taken over exactly. The PDQ folder goes into the package's *Folder* field; the package list
can be shown as a tree by it.

![Packages in the tree view by PDQ folder](docs/screenshots/en/packages-tree.png)

Sources:

- **Fetch from the PDQ server** (default, administrators only, needs an Inventory server running on Windows): enter the
  PDQ server and stored credentials. Inventory reads the newest backup in
  `C$\ProgramData\Admin Arsenal\PDQ Deploy\Backups`, compressed ones too (`.db.cab`, `.db.gz`); the account needs read
  access to `C$`. If the backup folder was changed in PDQ (*Preferences › Database*), enter the path as shown there
  under *Backup folder*, e.g. `D:\PDQ\Backups`. If the backup is older than 7 days, the dialog warns: whatever was
  changed in PDQ since then is missing.
- **Upload a file:** the XML export (*Export Package* or `PDQDeploy ExportPackages`) or a copy of the database
  (`Database.db` from a backup, never the file of the running server). For the XML export also enter the UNC path that
  `$(Repository)` stands for; the database brings it along.

Credentials stored in PDQ are not read from any source. The fetched or uploaded file is deleted after reading.

Before importing:

![PDQ import: package library suggestions and a name conflict](docs/screenshots/en/pdq-import-library.png)

- **Which packages are still installed?** compares the program of each package with the installed software from the
  scans of Inventory and optionally from PDQ Inventory (*Include PDQ Inventory from the same server* or upload the
  *PDQ Inventory database*). Under *Import these packages:* the selection can then be limited to *found on computers*,
  *not installed* and *cannot be checked*. Packages that only run scripts or uninstall something cannot be checked.
- **Package library:** for packages from the PDQ library the preview suggests a package from the
  [package library](#package-library) with the same program name; it is then created from there, approved like any library package, so only administrators can use it. Untick the suggestion
  to take over the PDQ package instead.
- **Copy installers into the package repository** (administrators only): copies `.msi`, `.msp`, `.msu`, `.exe`, `.bat`, `.cmd` and `.ps1`
  with their additional files into the package; with *Include Entire Directory* the whole folder. The server reads them
  with its own account, which needs read access to the share. Without this option the target computers start the
  installer straight from the share; then the computer accounts need read access.
- **Name conflicts:** per package *Rename* (suggests "Name (2)"), *Replace* or *Skip*, or via *On name conflicts for
  all*. Replacing keeps the existing package's id, schedules and references; until the next approval *Restore previous
  version* brings back the old state, but not approved. Packages from the package library are not replaced.

Imported packages are not approved – review and approve them before deploying. Target lists, schedules, history and
credentials are not taken over. Where Inventory cannot express a PDQ setting, the preview warns and takes the closest
match: registry conditions with a value comparison keep only the key check, operating system conditions do not
distinguish client and server, and "Stop Deployment with Success" is missing. Background and step mapping (German):
[docs/pdq-import.md](docs/pdq-import.md).

### Run context

Commands, PowerShell scripts and installations run as **Local System** by default. For everything that concerns the
user profile (HKCU, AppData, network drives) **Logged-on user** can be chosen per step: the runner then starts the
process in the active session with that user's rights. If nobody is logged on, the step is skipped. This requires the
runner to run as Local System (SMB + service or agent, not WinRM). For the duration of the run, script and package
files are placed in a folder readable by users under `%ProgramData%\InventoryRunner` – such steps must therefore not
contain secrets.

**Credentials user** runs a command, script or installation as the account of stored credentials, with its profile and
its own network access – for example to read from a share that the computer account (Local System) cannot reach. By
default it is the account the server reaches the computer with; any other stored credentials can be chosen per step,
while the server keeps reaching the computer with its usual ones. The runner asks the server for the password of
exactly the accounts the job's steps run as, encrypted ([account for agentless access](#account-for-agentless-access)); credentials used by
a package step cannot be deleted. The account needs the right *Log on as a batch job* on the computer: administrators
have it by default, other accounts get it through a group policy or the group *Performance Log Users*. Over WinRM a step
can only run as the account that connects; for another account the job uses SMB + service or the agent.

## Languages

The interface follows the browser language (English or German) and can be switched in the top bar; the choice is
kept in a cookie. `Inventory:Language` sets the server's default language, which is also used for entries written by
background jobs (audit log). The runner and agent only speak English – their messages are technical and stored as data.

**Adding a translation:** all texts are English in the source code and are translated through
`IStringLocalizer<SharedResource>` (Microsoft.Extensions.Localization). To add a language, copy
`src/Inventory.Core/Resources/SharedResource.de.resx` to `SharedResource.<culture>.resx` (e.g. `SharedResource.fr.resx`),
translate the `<value>` elements and keep the `name` attributes (the English texts) and the `{0}` placeholders as they
are. The new language appears in the switcher automatically after a build. `tests/Inventory.Tests/LocalizationTests.cs`
checks that every text used in the code has a German translation and that placeholders survive; extend it for your
language if you want the same safety net.

## Structure

| Project | Content |
|---|---|
| `Inventory.Contracts` | job manifest and result format (used by server and runner) |
| `Inventory.Agent.Core` | agent loop shared by all platforms: enrollment, polling, updates, results (netstandard2.0) |
| `Inventory.Agent.MacOS` | agent for macOS: inventory of a Mac (self-contained single file for osx-arm64 and osx-x64) |
| `Inventory.Core` | model, rules, interfaces, translations (`Resources`) |
| `Inventory.Data` | EF Core/SQLite, services (scan, packages, deployments, schedules …) |
| `Inventory.Remoting` | transports (SMB, WinRM, simulation), reachability, LDAP |
| `Inventory.Runner` | program for the target computer (net48) |
| `Inventory.Launcher` | launcher for the admin PC: opens remote access from `inventory://` links (net48) |
| `Inventory.Server` | ASP.NET Core: Blazor UI, REST API under `/api`, scheduler |

## Development under WSL2

The .NET 10 SDK is installed per user under `~/.dotnet` (`export PATH="$HOME/.dotnet:$PATH"`).

```bash
dotnet build && dotnet test          # also builds the net48 runner
dotnet run --project src/Inventory.Server --launch-profile http   # simulation, http://localhost:5101
./scripts/run-win.sh                 # real Windows process with real transports
```

- On Linux the server automatically runs in **simulation mode**: transports, reachability and AD return sample
  data. Steps whose name contains "fail" fail in the simulation.
- Real access (SMB, service control, Kerberos) only works as a Windows process. `run-win.sh` publishes to
  `%LOCALAPPDATA%\InventoryDev` and starts there; database and package files are then on NTFS.
- Environment-specific values (e.g. the allowed group) belong in `scripts/local.env`, which is not checked in;
  `run-win.sh` reads the file. Example: `Inventory__AllowedGroups__0='COMPANY\Domain Admins'`
- The server itself is no good as an SMB test target: local access always uses the account of the server process.

## Installation

1. Download `Inventory-Setup-x.y.z.exe` from the [releases page](https://github.com/erSitzt/inventory/releases/latest).
2. Run it as administrator on the Windows server. The wizard asks for port, allowed Windows groups and service
   account, creates the service "Inventory" and optionally opens the port in the firewall.
3. Open the interface at `http://<server>:5100` – or at `https://<server>:5101`, see [HTTPS](#https).

Program files live under `C:\Program Files\Inventory`, data and settings under `C:\ProgramData\Inventory`. Nothing
else needs to be installed on the server (.NET is included).

Unattended:

```
Inventory-Setup-x.y.z.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /PORT=5100 /GROUPS="COMPANY\Domain Admins"
```

More switches: `/SERVICEACCOUNT="COMPANY\svc-inventory" /SERVICEPASSWORD=…`, `/NOFIREWALL`, `/LOG=setup.log`.
The SHA-256 checksum of every release file is listed in `SHA256SUMS.txt`.

### HTTPS

The server answers over HTTP (`Urls`, default port 5100) and over HTTPS (default port 5101) at the same time. HTTPS is
set up under *Settings → HTTPS*; nothing has to be edited in `appsettings.json`.

- **Certificate**, one of:
  - **Self-signed** (default): Inventory creates it for the names of the server (full name, short name, `localhost`)
    and of the addresses entered for the agents and for HTTPS, valid for 824 days, and renews it with the same key 60
    days before it expires. Browsers do not trust it by themselves: *Download certificate (.cer)* and distribute it to
    *Trusted Root Certification Authorities* by group policy (Macs: a certificate profile of the MDM).
  - **Certificate store of the computer** (*Local Computer → Personal*, Windows only): choose a certificate from the
    list. Inventory remembers its name and always uses the newest valid certificate for it whose chain the server
    trusts – certificates of your Active Directory certification authority (autoenrollment) and Let's Encrypt
    certificates that [win-acme](https://www.win-acme.com/) puts there are renewed without any further step. The
    service account needs access to the private key (Local System has it).
  - **File on the server:** PFX/P12 with password, or PEM (the certificate followed by its chain; the key in the same
    file or a key file), e.g. from certbot or a script. Reloaded within an hour when it changes.
  - **Uploaded PFX file:** stored encrypted in the data directory; not renewed.
  - **Let's Encrypt, built in:** Inventory requests the certificate itself with the DNS check (dns-01) and renews it
    when a third of its lifetime is left (with 90-day certificates: 30 days before the end); a failed renewal is
    retried every 6 hours and raises the certificate alert. For the check Inventory sets a TXT record
    `_acme-challenge.<name>` in **Azure DNS** for a moment, so the server does not have to be reachable from the
    internet. The names (e.g. `inventory.example.com`, also `*.example.com`) must be in a public DNS zone hosted in
    Azure and point to the server in the internal DNS – the settings page warns if they don't. *Test certificate* uses
    the staging environment of Let's Encrypt (not trusted, generous limits) – try that first.

  A new certificate applies to new connections immediately, without a restart. An unusable one (expired, without
  private key, not meant for servers) is refused and the previous one stays. If the chosen certificate cannot be
  loaded at start, the self-signed one steps in and the page says why. The alert *The HTTPS certificate of the server
  expires soon or cannot be loaded* warns 14 days before the end.
- **Port:** changing it restarts the service. If the setup created the firewall rule for HTTP (`Inventory`), the server
  creates `Inventory HTTPS` for the HTTPS port itself; after `/NOFIREWALL` it leaves the firewall alone. If the port is
  taken, Inventory runs without HTTPS and the page says so.
- **Address and redirect:** the HTTPS address (e.g. `https://inventory.example.local:5101`) is derived from the address
  for the agents and the certificate, or entered. Links in notifications use it. *Redirect browsers from HTTP to HTTPS*
  sends page views there (off by default with the self-signed certificate); agents, scripts, the API, MCP and downloads
  keep working over HTTP. There is no HSTS – it would apply to every port of the host.
- **Sign-in:** Windows sign-in (Kerberos) works over HTTPS with the same SPN (`HTTP/<server>`). The HTTPS endpoint only
  speaks HTTP/1.1, because Negotiate does not work over HTTP/2. Microsoft Entra ID requires HTTPS for the redirect URI.
- **Azure DNS for Let's Encrypt:** in the Entra admin center create an app registration (*App registrations → New
  registration*, no redirect URI) and a client secret under *Certificates & secrets*. In the Azure portal, open the
  DNS zone, *Access control (IAM) → Add role assignment*, role **DNS Zone Contributor**, member: the app registration –
  on the zone only, not on the subscription. Enter tenant ID, client ID, secret, subscription ID, resource group and
  zone under *Settings → HTTPS*. The secret is stored encrypted; the ACME account key stays in the data directory.
- **An own Kestrel configuration** in `appsettings.json` (section `Kestrel` or an `https://` address in `Urls`) keeps
  working; the built-in HTTPS then stays off.
- **Agents** switch to HTTPS by themselves and keep the installed address as a fallback (see [Agent](#agent)).
- **Switched off:** `Inventory:Https:Enabled = false` in `appsettings.json`, e.g. behind a reverse proxy that handles
  TLS.

## Updating

- **In the interface:** the server checks GitHub every few hours. If there is a newer version, a notice appears at the
  top; *Settings → Updates* shows the changes and the "Update now" button. Automatic updates in a nightly maintenance
  window can be enabled there as well (default: off).
- **Manually:** run the new setup over the existing installation. Settings and data are kept.

Before every update through the interface the database is backed up, running deployments are awaited, and the result
is written to the audit log. Agents update themselves afterwards. Going back to an older version is only possible via
the backup (`backups`), because newer versions extend the database schema.

Self-update requires the service to run as Local System or with local administrator rights. The update check can be
disabled with `Inventory:Update:Enabled = false`.

> **About the chain of trust:** updates bring new program code onto the server and, through the agents, onto all
> managed computers. Releases are signed with the project's own, self-signed certificate as soon as one is committed
> under `installer/signing`; its public part is then shipped with every version. Such a version only installs a setup whose signature is
> intact and comes from one of the certificates of the *installed* version – a tampered or differently signed file is
> discarded. *Settings → Updates* shows whether your version checks signatures; a version built without a
> certificate (before one existed, or from a fork) only checks the checksum, which secures the transfer, not the origin.
>
> Self-signed means: the signature proves that an update comes from the same key as the version you already run, not
> who that is. Windows, SmartScreen and endpoint protection do not trust the certificate by themselves. If you want
> them to, distribute the `.cer` file to *Trusted Root Certification Authorities* and *Trusted Publishers* of your
> computers (group policy) – only after you have decided to trust the releases.
>
> `Inventory:Update:TrustedThumbprints` adds certificates (own builds), `Inventory:Update:RequiredPublisher` also
> accepts a publisher that Windows trusts, `Inventory:Update:AllowUnsigned` switches the check off.

### Creating a release (for maintainers)

A tag `vX.Y.Z` starts the pipeline (`.github/workflows/release.yml`): tests, publish, setup, ZIP, checksums, GitHub
release with automatically generated notes. Tags with a suffix (`v1.2.0-rc1`) are marked as pre-release and ignored
by the update check.

Signing: `scripts/new-signing-cert.sh --set-secrets` creates a self-signed code-signing certificate, stores it as the
secrets `SIGNING_CERT_PFX` (Base64 of the PFX file) and `SIGNING_CERT_PASSWORD` and writes the public certificate to
`installer/signing/`, which is committed. The pipeline then signs server, runner, launcher and setup, and refuses to
build a release whose signing certificate is not among the committed ones – servers could not install it. To change
the certificate, add the new one and keep the old one for one more release (see `installer/signing/README.md`).

### Settings page

*Settings* is split into areas in four groups: *Operation* (scanning and reachability, software deployment, agents),
*Security* (endpoint protection, sign-in and roles, HTTPS), *Integrations* (Active Directory, virtualization, AI
assistants, plugins) and *Server and data* (updates, reports, data and retention, export and import). The list on the
left shows the current state of each area in one line, e.g. how often the heartbeat runs; every area has its own
address (`/settings/agents`), so links and alerts lead straight to it. The search field above the list finds a single
setting by its name, its help text or a term such as *VPN* or *Passphrase*.

Changes are collected instead of being saved field by field: a bar at the bottom counts them, names the areas they are
in and saves or discards them all at once, and a changed row is marked *changed*. A setting that only matters when
another one is switched on sits indented below it and is greyed out until then. Leaving the page with unsaved changes
asks first. Buttons that do something at once – *Check now*, *Synchronize now*, *Renew secret*, the logo upload, the
download page and *Update now* – still take effect immediately.

### Configuration (`C:\ProgramData\Inventory\appsettings.json`)

| Key | Meaning |
|---|---|
| `Urls` | HTTP addresses of the web interface, e.g. `http://*:5100`; HTTPS is set up in the interface (see [HTTPS](#https)) |
| `Inventory:DataDirectory` | database, keys, package files (`repository`), photos (`photos`), backups (`backups`) |
| `Inventory:Language` | default language of the interface and of background jobs (`en` or `de`); users can switch in the top bar |
| `Inventory:Authentication` | `Windows` (default on Windows), `Oidc`, both (`Windows,Oidc`) or `None` |
| `Inventory:AllowedGroups` | Windows groups of the **administrators**, as name (`COMPANY\IT-Admins`) or SID. Default: local administrators (`S-1-5-32-544`) |
| `Inventory:Roles:Admin`, `Operator`, `Viewer` | Windows groups per role (see [Roles](#roles)); `Roles:Admin` adds to `AllowedGroups` |
| `Inventory:Oidc:TenantId` | Entra tenant (GUID or domain); for other providers use `Inventory:Oidc:Authority` instead |
| `Inventory:Oidc:ClientId`, `ClientSecret` | from the app registration |
| `Inventory:Oidc:AllowedGroups` | object IDs of the administrator groups or names of app roles |
| `Inventory:Oidc:Roles:Admin`, `Operator`, `Viewer` | groups or app roles per role; without any entry here or in `AllowedGroups` the server does not start |
| `Inventory:Update:Enabled`, `Repository`, `RequiredPublisher`, `TrustedThumbprints`, `AllowUnsigned` | update check, source of the releases, expected publisher of the signature |
| `Inventory:Catalog:Url` | address or path of the package library's `catalog.json` |
| `Inventory:Catalog:VersionsUrl` | folder with the version lists (`<winget-ID>.json`); empty = offer only the current version |
| `Inventory:Catalog:IndexUrl` | address or path of the search index `winget.json`; empty = disable the search over all of winget |
| `Inventory:Https:Enabled` | `false` = no built-in HTTPS (e.g. behind a reverse proxy); default on, see [HTTPS](#https) |
| `Inventory:Https:AcmeDirectory` | ACME directory of another certification authority instead of Let's Encrypt (e.g. an internal ACME CA) |
| `Inventory:Simulate` | `true` = no real access |

### Sign-in

Windows sign-in and OIDC can be enabled individually or together. If both are active, a chooser page appears; both
paths lead to the same session. The agent interface is independent of this (own keys).

#### Roles

Every sign-in gets the highest role its groups grant; an account without any role is rejected.

These are the defaults; an administrator can change them per function under *Permissions* (see below).

| Role | May |
|---|---|
| **Viewer** | see everything: computers, software, changes, deployments, packages, collections, schedules, reports |
| **Operator** | additionally scan and check reachability, deploy approved packages, cancel and retry deployments, use remote access, read the audit log |
| **Administrator** | everything else: create and edit packages (they run as Local System on every computer), package library, uninstall, remote commands, collections, schedules, computers, credentials, API tokens, settings |

Groups are configured per sign-in method (`Inventory:Roles:…` for Windows, `Inventory:Oidc:Roles:…` for OIDC). The
existing `AllowedGroups` settings keep their meaning as administrators, so an installation without `Roles` behaves as
before. API tokens carry a role of their own, chosen when the token is created; tokens created before roles existed
are administrator tokens. The same rules apply to the interface and the API: without the role, buttons are not
offered and API calls answer `403`.

```json
"Inventory": {
  "AllowedGroups": [ "COMPANY\\IT-Admins" ],
  "Roles": { "Operator": [ "COMPANY\\Helpdesk" ], "Viewer": [ "COMPANY\\IT-Audit" ] }
}
```

**Permissions.** Under *Permissions* an administrator sets the minimum role per function and channel – web interface,
REST API and MCP (AI assistants) – or switches a channel off for everyone ("Off (nobody)"). Example: viewer tokens may
read event logs through MCP while the API stays with operators. "All channels" sets a whole row at once, a preview shows
what a viewer, operator or administrator may then do and which MCP tools such a token gets, and every change lands in
the audit log as `Permissions changed`. The API and MCP use a change right away, open pages of other users after
reloading. Some fields stay fixed and show a lock with the reason: AI assistants never get remote commands, free log
paths or approving packages; fields without an MCP tool or API call are off; reading the inventory in the web interface
is the basis of every role. Credentials, API tokens, settings, notifications, plugins, the package library, agent setup,
data export and the permissions themselves always stay with administrators, and so does choosing stored credentials
for a computer, a remote command or a package step, or running a step as them: whoever may run remote commands or edit
packages below Admin uses the credentials set on the computer and cannot change steps that run as stored credentials.
Plugin actions keep the role their plugin sets. The defaults are the behaviour of earlier versions; *All to defaults* returns to them.

![Permissions](docs/screenshots/en/permissions.png)

**Operator areas.** Operators and viewers can be limited to the computers of certain collections ("may only act on Site B"):
`Inventory:OperatorScopes` lists groups (Windows groups, or for OIDC the group IDs or app roles) and the collections
their members may act on. Such users still *see* everything, but whatever they may do on computers – scanning, waking,
deploying, cancelling, retrying, remote access, and what *Permissions* grants them beyond that – only works on computers
that are currently members of those collections – dynamic collections count
as they are at that moment. Several matching entries add up; a user without a matching entry is not limited, and
administrators never are. Editing computers and editing collections are never available with an operator area, whatever
*Permissions* says: collections define the area, and a changed name or connection address could point an entry in the
area to any other computer. A collection name that does not exist grants nothing. The areas are read at sign-in, so a
change applies with the next sign-in. API tokens are not limited (only administrators create them). Remote access is
started from the operator's own PC with their own Windows rights; the area only decides what Inventory offers.

```json
"Inventory": {
  "Roles": { "Operator": [ "COMPANY\\Helpdesk" ] },
  "OperatorScopes": [
    { "Groups": [ "COMPANY\\Helpdesk-SiteB" ], "Collections": [ "Site B" ] },
    { "Groups": [ "COMPANY\\Field-Service" ], "Collections": [ "Laptops" ] }
  ]
}
```

**Setting up Microsoft Entra ID**

1. In the Entra admin center under *App registrations* create a new registration, platform **Web**, redirect URI
   `https://<server>:<port>/signin-oidc`. Entra only accepts HTTPS (exception: `http://localhost`).
2. Under *Certificates & secrets* create a client secret.
3. Get the authorization into the token – one of the two options:
   - *Token configuration → Add groups claim → Security groups* (ID token, group ID). `Inventory:Oidc:AllowedGroups`
     then takes the **object IDs** of the groups. For users with more than 200 groups Entra omits the claim; use the
     second option then.
   - Create *app roles* and assign them to users or groups (enterprise application → users and groups).
     `AllowedGroups` then takes the **value** of the role.
4. Add the configuration (the secret does not belong in the repository but in `C:\ProgramData\Inventory\appsettings.json`
   on the server, or in `scripts/local.env` for development):

```json
{
  "Inventory": {
    "Authentication": "Windows,Oidc",
    "Oidc": {
      "TenantId": "<tenant ID>",
      "ClientId": "<application ID>",
      "ClientSecret": "<secret>",
      "AllowedGroups": [ "<object ID of the group or name of the app role>" ]
    }
  }
}
```

HTTPS is set up under *Settings → HTTPS* (see [HTTPS](#https)). An own `Kestrel` section in `appsettings.json` still
works and turns the built-in HTTPS off.

**API tokens** for scripts are created in the interface under *API tokens* and work in every sign-in mode:

```bash
curl -H "Authorization: Bearer inv_…" https://<server>:<port>/api/computers
```

With Windows sign-in enabled, `curl --negotiate -u : …` works as well.

### Notifications

Under *Notifications* administrators set up the channels the server sends messages through.

| Channel | Settings |
|---|---|
| E-mail | Mail server and port, encryption (STARTTLS on 587, SSL/TLS on 465, or none for a relay in your own network on 25), optional sign-in with one of the stored credentials, sender address and recipients (several, separated by comma or line break). *Appearance*: *designed* (HTML with a text part for programs without HTML: a header with the logo and the severity, the affected computers as a table with links, buttons to open Inventory and the rule) or *text only*. The logo is the organization logo from *Settings → Reports* if one is set, otherwise the one of Inventory; it travels inside the message, so mail programs show it without loading anything. The subject starts with `[Inventory]` and the name of the alert rule. |
| Webhook | Address and format: *Microsoft Teams* (an adaptive card for a webhook created with a Teams workflow: a coloured header, details, one line per affected computer – up to ten, then a count – and buttons; no pictures, as Teams fetches them from the cloud and could not reach an internal server), *Slack* (blocks, also understood by compatible services) or *Generic* – a JSON object `{"source":"Inventory","title":…,"text":…,"severity":"info"\|"warning"\|"error"\|"resolved","link":…,"timeUtc":…,"rule":…,"facts":[{"label","value"}],"items":[{"name","link","detail","value","level"}],"more":…,"note":…}`; `title` carries the rule name in front, as before. |

A webhook address usually contains the secret that allows posting, so it is stored encrypted like passwords and never
shown again; error messages do not repeat it. *Send test* delivers a sample message through one channel, also through
a disabled one. The outcome of the last delivery is shown per channel.

**Alert rules** on the same page decide what is reported:

| Trigger | Reports |
|---|---|
| A computer enters a collection | the computers that are new in the collection since the last check. Dynamic collections are the rule language: "antivirus off", "not seen in AD for 60 days" or "disk nearly full" are collections, the rule reports who enters them. |
| A collection reaches a number of members / scan errors reach a number of computers | once when the number reaches the threshold, and again only after it had dropped below. |
| A deployment finishes with failures | every finished deployment with failed computers, with a link to it. |
| A licence is exceeded | a licence for which more installations are found than licences are recorded, once when that happens. |
| A computer is added | new computers, however they arrive (by hand, import, directory synchronization, agent). |
| A new device appears on the network | addresses the device scan finds for the first time. |
| A deployment waits for approval | an AI assistant asks to deploy a package that is not approved yet. |
| The HTTPS certificate of the server expires soon or cannot be loaded | at most once a day, from 14 days before it expires. |
| A schedule fails or is missed, the Active Directory synchronization, the database backup, the server update or a plugin job fails | the failure with its reason. |

Apart from checks (below), only changes are reported: what already applies when a rule is created is its starting point, and earlier deployments
are not reported afterwards. Collections and the inventory are checked every five minutes, failures of services are
reported within a minute. *Pause after a message* keeps a rule quiet for a while; what happens during the pause is
not reported later. If no channel accepts a message (mail server down), nothing is lost:
the rule finds the change again at the next check, and failures of services are retried for about ten minutes. A rule
sends to all enabled channels or to the ones chosen. Links in messages use the HTTPS address of the server, or the
address from *Settings → Agents* when HTTPS is not set up.

**Checks** are alert rules that look at every computer, or at the network, and keep what they find as open problems:

| Check | Finds | Default |
|---|---|---|
| A drive is almost full | fixed drives with less free space than both limits, so a large drive with a low percentage but plenty of space is not reported; optionally only the system drive (C:, on a Mac /). Red below half the percentage or a quarter of the gigabytes. | 10 % and 20 GB |
| A disk reports a health problem | physical disks the system reports as *Warning* or *Unhealthy*. | – |
| Antivirus protection is off or outdated | no active real-time protection (neither Defender nor another registered product), or outdated definitions. | – |
| The firewall is off | a Windows firewall profile (domain, private, public) or the Mac firewall switched off. | – |
| The system drive is not encrypted | BitLocker or FileVault off on the system drive. | – |
| Security updates are pending too long | security updates are waiting and nothing has been installed for the given days. | 14 days |
| A restart is pending too long | a restart is needed to finish updates and the computer has been running for the given days. | 7 days |
| A computer has not been seen for a while | neither a domain logon nor a sighting by Inventory for the given days. | 14 days |
| The last scan is too old | no scan for the given days, or never scanned. | 7 days |
| A battery is worn | battery capacity below the given percentage of the original. | 60 % |
| A warranty ends soon | the warranty ends within the given days or has ended. | 30 days |
| An automatic service is not running | services set to *Automatic* that are stopped; red when the service ended with an error. Without a list of its own, services with delayed or trigger start and services that ended without an error are left out; agents before this version do not report these details, so for them only the exceptions apply. Names and display names, `*` as a wildcard. | all automatic services except gupdate, gupdatem, edgeupdate, edgeupdatem, sppsvc, MapsBroker, RemoteRegistry, tiledatamodelsvc, WbioSrvc |
| A network device is unreachable | devices of the chosen kinds that the last device scan of their range no longer found and that have not been seen for the given hours; ranges without a scan schedule report nothing. | 2 hours; switches, routers, firewalls, access points, storage, printers, hypervisors, UPS |
| Printer supplies run low | toner, ink and other supplies below the given percentage; red when empty. | 10 % |
| A subnet is almost full | subnets in *IP addresses* with fewer free addresses than both limits; red when none is left, below half the percentage or below a quarter of the addresses. | 10 % and 10 addresses |
| A virtualization host is not connected | hosts the virtualization management reports as not connected. | – |

A check of computers applies to all computers or to the members of one collection. Each problem is reported once – several in
one message, one line per drive or computer – and stays open until the check no longer finds it; then the rule
reports it as resolved, unless that is switched off. A reminder of problems still open can come daily or weekly. When
a rule starts, it reports the problems that already exist, or takes them as its starting point. If a computer leaves
the collection or is deleted, or the trigger or limits of the rule change, its problems close without a message;
problems that were never delivered close silently, too. The tab *Open problems* lists what the checks currently
find, filtered by rule; nothing needs to be acknowledged. While a check is edited, the dialog shows what it would
find right now, and *Send preview* sends that message with real data to the chosen channels.

Instead of right away, a check can report once a day at a chosen hour (server time). All daily rules with the same
hour and channels share one summary, *What needs attention today*: one line per rule with its open problems, what is
new and what was resolved since the last summary, and a link to the problems. If the server is down at that hour, the
summary follows at the next run; if no channel accepts it, it comes again.

Checks read what the last scan delivered; they do not watch the computers themselves. A drive that fills up is
noticed after the next scan of the computer, so a scan schedule (for example daily) keeps the checks meaningful.
Messages say how old the data is, and the preview points out computers that have not been scanned for a week.
The checks of the network rely in the same way on the device scan of the ranges, on *IP addresses* and on the
synchronization of the virtualization hosts.

The server needs an outbound connection to the mail server or the webhook service. Webhooks use the proxy from the
system settings of the service account; mail is sent directly.

### Reports

A report is a saved list. Administrators set it up under *Reports*; everyone who may use the interface can open it.

| Setting | Meaning |
|---|---|
| Source | *Computers* (one row per computer, about 60 columns from inventory, security, directory and asset data), *Installed software* and *Pending updates* (one row per computer and entry), *Deployments* (one row each with the numbers of succeeded, failed, cancelled and open computers) or *Changes* (the inventory history) |
| Collection | limits the rows to the computers of a collection – dynamic collections are evaluated every time the report runs |
| Period | for deployments and changes: the number of days back (default 30) |
| Columns and order | which columns appear, and the column to sort by. Numbers sort as numbers; empty values come last. |

Every report can be opened in the browser and downloaded in three formats, also through the API
(`/api/reports/saved`). A report returns at most 100,000 rows.

| Format | |
|---|---|
| CSV | semicolon-separated, UTF-8 with BOM |
| Excel | one sheet with a fixed, filterable header row; numeric columns are numbers, everything else is text, so nothing is ever evaluated as a formula |
| PDF | A4 landscape: header with title, source, date and – if set under *Settings → Reports* – organization name and logo; the description above the table; the coloured header row on every page; page numbers in the footer. Long values wrap onto up to three lines, then they are shortened. A table too wide for one page first narrows its widest columns, then continues on further pages with the first column repeated. At most 5,000 rows – for longer lists use Excel. Characters outside the Western European character set appear as `?`. |

**Examples:** on first start the server adds eleven reports named "Example: …": hardware overview, security status,
patch status, asset list, operating systems, Windows 11 requirements, installed software, pending updates,
deployments of the last 30 days, changes of the last 7 days and *possibly decommissioned*. The last one lists the
computers that are presumably decommissioned or no longer in AD, the longest silent first, with last AD logon, last
sighting by the inventory and OU; it filters through the dynamic collection "Example: Possibly decommissioned" created
with it. Existing installations get this report once with the update. Use them as they are, or *Duplicate* one and
adjust the copy. Deleted examples do not come back. Their names follow the server language (`Inventory:Language`).

**By e-mail on a schedule:** a schedule with the action *Send report* runs the report daily, weekly, monthly or at
intervals and sends it through one notification channel or all enabled ones. E-mail channels get it as an
attachment in the chosen format (Excel, PDF or CSV), webhooks a note with the number of rows and a link. If no channel accepts it, the schedule shows the
reason and an alert rule for failed schedules reports it. Deleting a report or a channel also deletes the schedules
that send through it.

### Audit log

Every entry records the user, the role at that moment and the source (web interface, API, API token, agent or server).
Sign-ins, sign-outs and rejected sign-ins are logged as well. The direct Windows sign-in authenticates every connection
anew, so it produces one entry per user every ten hours instead of one per request. Requests with an unknown API token
are not written to the audit log (they appear in the server log).

Entries are kept for 730 days by default; the period is set under *Settings* (0 keeps everything). The page filters by
user, action, period and text and exports the result as CSV – the export itself is logged.

### API

The REST interface is documented at `/api/docs` (interactive, with example calls for curl and other clients); the
OpenAPI description is at `/api/openapi.json` and can be imported into Postman, PowerShell or code generators. Both
addresses require the same sign-in as the rest of the API.

Errors come back as Problem Details (`application/problem+json`) with a status code, never as an HTML page; this also
applies to `/mcp`. A temporary error (the server is restarting, the database is busy) is a 503 with `Retry-After`;
an unexpected one is a 500 with a `requestId` that finds the matching entry in the server log.

| Area | Endpoints |
|---|---|
| Search | the global search across all types (`GET /api/search?q=…&types=computer,subnet`) |
| Computers | list, also filtered like the computer list search (`GET /api/computers?search=10.0.1.*`), create, query, delete, check reachability, wake (Wake-on-LAN), inventory scan, installed software, hardware details, RDP file, run command or PowerShell script, read the event logs (`POST /api/computers/<id>/events`) |
| Packages | list, create, change, delete; add, change, move and delete steps; upload and delete files (`curl -T setup.msi …/api/packages/<id>/files/setup.msi`); set the detection (`detection`, `verifyAfterInstall`) and read name, version and product code of an uploaded MSI (`…/api/packages/<id>/msi/setup.msi`) |
| Deployments | start (also with a pilot group), list, query progress per computer, cancel, release the computers waiting for the pilot group |
| Log files | log sources: list (all), create, change, reset, delete, test on a computer (administrators); list, read and search the files of sources (all roles), a free path only for administrators |
| Collections | list, create, change, delete; add and remove members of static collections; parent in the tree view (`parentId`; moving with `PUT /api/collections/<id>/parent`, `null` = top level); maintenance window per collection (`maintenanceWindow`) and the default window (`/api/settings/maintenance-window`) |
| Schedules | list, create, change, delete, run now |
| API tokens | list, create with a role (the secret is shown once), delete – administrators only |
| Credentials | list (never with the password), create, change (e.g. rotate the password), make default, delete – administrators only |
| IP addresses | subnets with the status of every address, find free addresses (checked by ping), reserve and release – reserving for operators and administrators |
| Reports | computers and software as CSV or JSON |
| Audit log | entries as JSON (`/api/audit`) or CSV (`/api/audit/export.csv`), filtered by user, action, period and text – operators and administrators |
| MCP | `/mcp` for AI assistants, see [AI assistants (MCP)](#ai-assistants-mcp) |
| Plugins | installed plugins (administrators), plugin actions: list and run |

The protocol between agent and server (`/api/agent/…`) is not part of the documented API.

**Backup and housekeeping.** Once a day the server writes a consistent copy of the database to `backups` and, next
to it, the keys as `…-keys.zip` – without them the stored passwords of a backup are unreadable; 14 copies are kept.
On Windows the keys are bound to the server (DPAPI), so they restore on the same machine. Package files
(`repository`) and photos (`photos`) are not part of the backup: include these folders in the backup of the server,
above all the photos, which cannot be downloaded again. For a
backup that restores on another computer, use the [export](#moving-to-another-server-export-and-import).

After the backup the server removes what has outlived its retention – audit entries and finished deployments
(*Settings*, 730 days each by default, 0 = keep everything), inventory changes after two years – and tidies the
database; if a large share of the file has become free, it is rewritten once no deployment is running. Deployments
of required schedules stay, because the schedule recognises by them where the package already is.

### AI assistants (MCP)

Inventory has a built-in [MCP](https://modelcontextprotocol.io) server, so AI assistants such as Claude (Claude Code,
Claude Desktop), GitHub Copilot in VS Code or other MCP clients can work with the inventory directly. Ask, for example,
"which servers are missing security updates", "who still has Java 8", "give me three contiguous free IPs in Servers and
reserve them for the new SQL cluster", "scan PC-0815", or "which errors did deployment 39 leave in the event logs".

An administrator switches it on under *Settings → AI assistants (MCP)*; it is off until then. The endpoint is
`https://<server>/mcp` (Streamable HTTP). Clients sign in with an [API token](#api) (`Authorization: Bearer inv_…`),
and the token's role decides what the assistant may do (by default as below; *Permissions* changes it per tool group, see [Roles](#roles)):

| Role | Tools |
|---|---|
| Viewer | search computers and their details, software on a computer, find software and who has it, missing updates, collections, packages, deployments with the output of their steps (`get_deployment_output`), network devices, IP subnets and their addresses, the Windows Update policy of a computer with its GPOs, virtualization hosts with their VMs (which ESXi, XCP-ng or Hyper-V host a VM runs on, also VMs without an agent), Microsoft licensing; log files of log sources: list, read, search across computers (`list_log_sources`, `list_logs`, `read_log`, `search_logs`) |
| Operator | additionally: scan, check reachability, wake computers; deploy packages and cancel deployments; create packages and add files to them; run a script on computers (`deploy_script`); read the event logs of computers or of the target computers of a deployment during their installation (`query_event_log`, the Security log only with an administrator token); find free IPs, reserve and release them; start the IP and device scans; read the audit log |

**Packages from an assistant need a person.** Packages created over MCP (`create_package`, `deploy_script`) are named
`MCP: …`, marked as created by an AI assistant and never approved. The assistant can add files to them – downloaded by
the server from a URL (optionally checked against a SHA-256, up to 2 GB), inline as Base64 up to 10 MB, or uploaded
with `PUT /api/packages/{id}/files/<path>` – and change only its own packages, never ones created by people. Downloads
only reach public addresses; internal servers such as a build artifact server have to be listed under *Settings → AI
assistants (MCP) → Internal download hosts*, and loopback and link-local addresses (cloud metadata) are always blocked,
also after redirects. Deploying a
package that is not approved creates a request instead: under *Deployments → Waiting for approval* an administrator
signed in to the web interface sees the steps with their scripts, the files and the target computers and chooses
*Approve and start* or *Reject*; nothing changed in the meantime gets approved unseen. Such packages cannot be
approved over the API, not even with an administrator token. Once approved and unchanged, the assistant deploys the
package directly; any change withdraws the approval. New requests can raise an alert (*A deployment waits for
approval*), e.g. by mail or to Teams.

Other administrator actions (changing packages made by people, remote commands, credentials, settings, deleting
computers) are not offered, not even with an administrator token. Operator scopes apply as in the API. Every action of an assistant is logged in
the audit log with the source *MCP*, and the MCP hints mark which tools change something, so clients ask before using
them. Claude Code, for example:

```
claude mcp add --transport http inventory https://<server>/mcp --header "Authorization: Bearer inv_…"
```

The settings page shows the address of the own server and the entry for VS Code (`.vscode/mcp.json`). Other clients take
the same URL and header in their own configuration format.

### AI chat (own AI endpoint)

Without Claude or another MCP client, Inventory can show a chat of its own: a button in the header opens a panel on the
right that stays open while you move between pages. It talks to an AI endpoint you choose and uses the same tools as
the [MCP server](#ai-assistants-mcp), so it answers "which computers are missing updates" or "start a device scan" just
like an external assistant.

The chat is off. Switched off it is invisible – no button, no panel, no permission, no help – except for its switch
under *Settings → AI chat*. An administrator switches it on there and enters the endpoint: any endpoint with the OpenAI
chat completions interface and function calling (OpenAI, Azure OpenAI v1, Ollama, LM Studio, vLLM, LiteLLM, OpenRouter,
Mistral and others), the model and, if needed, the API key (stored encrypted). *Test* checks that the model calls tools. The button appears without a restart, once endpoint and model are set.
Until the switch has been saved in the app once, `"Inventory": { "Chat": { "Enabled": true } }` in `appsettings.json`
(the switch before 0.58) still turns the chat on.

- **Data leaves the server.** Questions and everything the tools return for them (computer names, users, IP addresses,
  software) go to the endpoint. Choose one your organisation allows for this data, ideally one in your own network.
- **Same rights as the user.** The chat acts as the signed-in user: role, operator area and the *MCP* column on
  *Permissions* decide which tools it gets. Who may open it at all is the permission *Use the AI chat* (default: viewers).
  The switch for external MCP clients does not need to be on.
- **Actions only after confirmation.** Tools that only read run directly; everything that changes something (scans,
  wake-up, deployments, reservations, plugin actions) shows a card with the tool and its arguments and runs only after
  *Run*. Every tool call is in the audit log with the user and the source *AI chat*.
- **Conversations per user.** Each user sees only their own conversations; conversations without a new message are
  removed after the retention time (default 90 days, 0 keeps them). Without sign-in nothing is stored: a conversation
  ends when the page is reloaded.

The chat reaches the tools through the server's own `/mcp` address. If the address the server listens on does not work
for that (e.g. behind a special binding), enter the full URL under *Address of the own MCP server*. It must be an
endpoint this server listens on (scheme, address and port, path `/mcp`): the chat sends the user's token nowhere else,
not to another service on the same machine either, and uses no proxy for it.

### Reading photos (AI)

Switched off by default. Under *Settings → Reading photos (AI)* an administrator can let an AI model read the type
plates and labels on [photos](#photos): model, product number, serial number, inventory number, IP address and name.
Photos are read in the background after the upload, one after the other; *Read now* catches up on older ones.

- **Nothing is changed by itself.** The photo shows what was read next to the inventory: *new* (the inventory has no
  value yet), *differs* or *agrees*. A value is only stored with *Take over*, which needs the permission to edit devices
  or computers and is in the audit log. For computers only the inventory number can be taken over, because model and
  serial number come from the scan; IP address and name are only compared.
- **Several devices on one photo** are told apart by serial number, inventory number, MAC address, IP address or name.
  If nothing fits, choose the device under *Belongs to*. Characters that look alike on a label (O and 0, B and 8) are
  not reported as a difference.
- **Frames on the photo** show where each device is. Click a frame, or its number in the list below, to highlight the
  device with its values. A dashed orange frame marks a device that is not assigned yet. *Adjust frames* moves, resizes,
  adds and removes them with mouse, finger or arrow keys; reading the photo again replaces them. Whether the positions
  are right depends on the model; one that gives none that can be used simply gets no frames.
- **Small print is read twice.** After the whole photo, the model gets an enlarged section of each device it found (up to
  20 per photo), because small serial numbers are easily misread otherwise. A section that shows a different device is
  ignored. This takes longer and needs one more request per device; switch it off with *Read each device again, enlarged*.
- The overview shows the number of hints on each photo; *Mark hints as done* removes it.

**Endpoint:** by default the address and key of the [AI chat](#ai-chat-own-ai-endpoint) are used, also while the chat
itself is switched off, optionally with another model. *Own endpoint for photos* sends them somewhere else, with its own
model and key; the key of the chat never goes there. The model must be able to read images: *Test the connection* sends
a small test label and checks the answer. Every photo goes to this endpoint with everything visible on it, so use one
your organisation allows for this data.

### Plugins

Plugins extend Inventory for things that don't belong in the product: a page for an in-house system, a tab on the
computer page, an action such as "create ticket" or "move to OU", a regular sync with another system, or tools for
[AI assistants](#ai-assistants-mcp). A plugin is a .NET 10 class library (a Razor class library if it brings pages or
tabs) built against the `Inventory.Plugins` package attached to every release.

| Extension point | What it adds |
|---|---|
| `PluginNavItem` + a component with `@page` | a page with its own menu entry; `MinRole` only hides the menu entry, so protect the page itself with `@attribute [Authorize(Policy = PluginPolicies.Operator)]` |
| `PluginComputerTab` | a tab on the computer page (gets `ComputerId`) |
| `PluginSettingsSection` | a section under *Settings* |
| `IComputerAction` | an action for selected computers: in the list's *Actions* menu, on the computer page, via `POST /api/plugins/actions/{id}` and the MCP tool `run_plugin_action` |
| `IPeriodicJob` | regular work, e.g. a sync; never runs twice at once, errors appear on the plugins page and can raise an alert |
| `PluginMcpTools` | MCP tools, filtered by role like the built-in ones |
| `CustomField` + `InventoryScript` / `ICustomFieldStore` | own inventory data per computer, see below |

The entry point is a class implementing `IInventoryPlugin`, marked with `[assembly: InventoryPlugin(typeof(MyPlugin), ApiVersion = "1.0")]`.
In `ConfigureServices` it registers its contributions and services; it can use the server's services such as
`ComputerService`, `CollectionService`, `SettingsService` or `AuditService` (reference `Inventory.Core.dll`/`Inventory.Data.dll`
from the installation with `Private=false`; these are not a stable interface and may change with updates). Actions
respect a minimum role and the operator scopes and are logged in the audit log. The repository contains a complete
example in `samples/Inventory.Plugin.Sample`.

**Own inventory data.** A plugin registers fields (`CustomField`: key `<plugin id>.<name>`, title, type text, number,
date or yes/no) and fills them in one of two ways:
- an `InventoryScript`: PowerShell that runs on the computer after every successful scan (as a second job over the same
  transport, with the same target-name check, only if the computer answered under its own name) and prints one JSON
  object, e.g. `@{ version = '1.2' } | ConvertTo-Json -Compress`. Invalid output keeps the previous values; the last run
  and any error appear on the computer;
- `ICustomFieldStore.SetAsync` from the plugin's own code, e.g. a job that syncs from a CMDB.

The values appear on the computer page under *Custom data*, as optional columns (*Columns*) and in the search of the computer list,
in collection rules (*Custom field*), as report columns, in the computer's change history (category = plugin name), in
`GET /api/computers/{id}` (`customValues`) and in the MCP tools `get_computer` and `search_computers`. They are deleted
with the computer and are part of the export.

**Installing:** copy the build output into its own folder under `C:\ProgramData\Inventory\plugins\` – the main DLL
named like the folder, e.g. `plugins\Contoso.Tickets\Contoso.Tickets.dll` – then switch it on under *Plugins*
(administrators) and restart the service. Assemblies the server already has (ASP.NET Core, MudBlazor, Inventory.*)
always come from the server; only additional dependencies come from the plugin folder. The plugins page shows the
state, what each plugin contributes, its jobs, the publisher named in the certificate of a signed DLL (not verified
against the file) and a SHA-256 over all files of the plugin folder.

**Compatibility and safety:** the server loads a plugin only if its API version has the same major version and at
most the server's minor version; otherwise it shows why. A plugin runs with the full rights of the Inventory service.
Only switch on plugins you trust: if any of its files changes, the plugin stays off until an administrator switches it
on again. Errors while loading or in a job affect only that plugin.

## Moving to another server (export and import)

*Settings → Export and import* writes the complete state of an installation into one ZIP file and loads it into
another one – for example from a demo laptop onto the production server. Unlike the daily backup, the export is not
bound to the computer, so it also works as a backup that can be restored anywhere.

**Export.** Choose a passphrase (at least 8 characters) and whether the package files should be included. The file
contains the database – computers with inventory and history, packages, collections, schedules, deployments, reports,
alert rules, notification channels, credentials, virtualization and licensing data, network devices, settings, API
tokens and the audit log – and the photos of devices, plus the package files (`repository`) if selected. Stored passwords, webhook addresses,
SNMP communities and users and the enrollment secret for agents are encrypted with the passphrase (PBKDF2-SHA256 and AES-GCM);
nothing secret is in the file in plain text. The file can be downloaded once.

**Import.** Install Inventory on the new server, sign in as administrator, choose the export file and enter the
passphrase. Inventory checks the file and the passphrase, refuses exports from a newer version, brings the data up to
its own database schema and encrypts the secrets with the keys of the new server. The import then **replaces** all
data of the installation with the next start: *Restart now* restarts the service (through the recovery options the
setup configures); without a service, stop and start Inventory. The previous database with its photos – and the previous package files
if the export brings its own – is kept in `backups\before-import-…`. Merging several installations is not supported.

Not part of the export:

- the configuration of the server (`appsettings.json`: port, sign-in, allowed groups and roles, OIDC, certificate) –
  set it up on the new server;
- the daily backups, downloads and caches;
- settings that belong to the old computer when the import comes from another one: the agent server address, HTTPS
  (port, address, certificate), the server addresses of the network map and the last run of the AD synchronization
  and of the heartbeat;
- the agent download page without sign-in: it is closed after every import and has to be opened again on purpose;
- agents: their computers come along, but installed agents keep reporting to the old server until they are rolled out
  again from the new one (*Settings → Agents*).

## Roadmap

[ROADMAP.md](ROADMAP.md) lists what is planned for the next releases – more robust deployments (reboot and resume, detection rules, uninstall, maintenance windows), roles, deeper inventory and compliance, alerts and reports – with the reasoning behind each item and what is deliberately left out. Every item is a GitHub issue in the milestones [v0.2](https://github.com/erSitzt/inventory/milestone/1), [v0.3](https://github.com/erSitzt/inventory/milestone/2) and [v0.4](https://github.com/erSitzt/inventory/milestone/3).

## License

[MIT](LICENSE). Inventory uses, among others, MudBlazor (MIT), Cytoscape.js (MIT), Entity Framework Core and ASP.NET Core (MIT) and
SQLite (public domain). HEIC photos are opened with [libheif](https://github.com/strukturag/libheif) (LGPL-3.0), which is
shipped unmodified as a separate file (`wwwroot/lib/libheif`). Sections of photos are cut out with
[SkiaSharp](https://github.com/mono/SkiaSharp) (MIT).
