using Inventory.Core;
using Microsoft.Extensions.Localization;

namespace Inventory.Server.Services;

/// <summary>Hilfe zu einer Seite: kurzer Zweck und die Handgriffe, die neue Benutzer zuerst brauchen.</summary>
/// <param name="Section">
/// Anker (ohne #) des Abschnitts in der README. Er wird übersetzt wie jeder Text: die Übersetzung ist der Anker desselben
/// Abschnitts in der README der jeweiligen Sprache.
/// </param>
public sealed record HelpTopic(string Title, string Intro, IReadOnlyList<string> Tips, string? Section = null);

/// <summary>Hilfetexte je Seite, ausgewählt über den Pfad der aktuellen Adresse.</summary>
public static class HelpTopics
{
    /// <param name="chatEnabled">Ohne den Schalter für den KI-Chat gibt es auch keine Hilfe dazu.</param>
    public static HelpTopic For(string relativePath, IStringLocalizer<SharedResource> L, bool chatEnabled = false)
    {
        var parts = relativePath.Split('?', '#')[0].Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var page = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";
        var detail = parts.Length > 1;
        return (page, detail) switch
        {
            ("computers", true) => new(L["Computer details"], L["Everything the last scan found about one computer, plus its asset data and history."],
            [
                L["The tabs show hardware, software, apps, hotfixes, disks, network, services, security, local users, profiles and the change history."],
                L["\"Scan now\" refreshes the inventory; \"Run command\" and \"Remote access\" act on this computer only."],
                L["\"Edit\" holds the asset data (owner, location, warranty …), the credential and the transport for this computer."],
            ], L["inventory-per-computer"]),
            ("computers", false) => new(L["Computers"], L["All computers Inventory knows, with reachability, last scan and security indicators."],
            [
                L["Add computers by name, import them from Active Directory (Settings) or let the agent enrol them."],
                L["Select computers with the checkboxes to scan, deploy, run a command, wake them or install the agent."],
                L["The filters and the search narrow the list; the CSV export can be edited and imported again for asset data."],
                L["Scans need a stored credential with local administrator rights on the computers, or the agent."],
            ], L["computer-list"]),
            ("devices", true) => new(L["Device details"], L["Everything the device scan found out about one network device, without signing in to it."],
            [
                L["\"Edit\" gives the device a name, fixes a wrongly detected type and holds notes; the next scan keeps them."],
                L["\"What the device reports\" shows the raw clues (SNMP, banners, web page, certificate) the detection used."],
                L["Printers that answer SNMP show their supplies and page count."],
            ], L["network-devices"]),
            ("photos", _) => new(L["Photo inbox"], L["Photos from a tour through server and network rooms that do not belong to a device yet."],
            [
                L["Add all photos at once; on a phone or tablet the camera opens directly. HEIC photos from iPhone and iPad are converted."],
                L["With \"Reading photos (AI)\" in the settings, the labels are read and the device is suggested by serial number, inventory number, MAC address, IP address or name."],
                L["Without a suggestion, open the photo and choose the device. A photo can show several devices."],
                L["Photos of deleted devices appear here as well."],
            ], L["photo-inbox"]),
            ("devices", false) => new(L["Network devices"], L["Printers, switches, routers, storage, Linux servers and everything else found in the address ranges you enter."],
            [
                L["Add address ranges on the second tab; the server scans them itself with ping, common ports, SNMP (v1, v2c and v3) and the web interface of the devices."],
                L["Enter the SNMP communities and SNMPv3 users of your network (\"SNMP access\"); without them, only \"public\" is tried and many devices give less away."],
                L["Switches report their LLDP neighbors and MAC tables: the device page lists ports and neighbors, the computer page names the switch port of each network adapter, and the map draws the links."],
                L["\"Not inventoried\" marks Windows computers on the network that are missing from the computer list; \"Add to computers\" takes them over."],
                L["A schedule with the action \"Network device scan\" keeps the list current; an alert rule reports new devices."],
            ], L["network-devices"]),
            ("network", _) => new(L["Network map"], L["The cabling of the switches, their ports, the path of any device to the gateway, the subnets with their routers, and an overview with findings, derived from the inventory and the device scan."],
            [
                L["\"Cabling\" shows how switches are connected (LLDP) and what is at their ports (MAC tables): devices, the computers per switch and hypervisor hosts with their VMs; click a node for its ports and connections."],
                L["\"Overview\" lists findings such as LLDP neighbors outside the inventory, virtual machines without a known host or ports with many addresses; click a finding to see it in the map."],
                L["\"Switch ports\" shows every port of a switch, colored by what is connected; click a port for its neighbor, link state and the addresses learned there."],
                L["\"Path\" finds where a computer, device, VM or MAC address is connected and the way up to the gateway, with the evidence for each step."],
                L["Subnets come from the address and mask of each computer's network adapters, the interfaces of routers (SNMP) and the CIDR ranges of the device scan."],
                L["Gateways that belong to the same router or firewall (same interfaces, MAC address, serial number, SNMP name or SNMP engine ID) are one device in every view; \"Merge gateways\" joins them by hand and suggests gateways with the same TLS certificate. The device scan of all ranges also checks the computers' default gateways."],
                L["The device scan traces the path from the server into every subnet; the hops connect routers with each other and show where the server sits."],
                L["\"Subnets\" starts with subnets and routers only; click a subnet to show its devices and computers, and a computer group to show the single computers."],
                L["Search, the subnet selection and the type chips narrow the view; \"Save as PNG\" exports the current diagram."],
                L["Administrators can limit the map to the relevant networks (\"Relevant networks\"); home networks of notebooks then only count under \"Home and other networks\", and traceroute and the gateway check stay inside."],
            ], L["network-map"]),
            ("virtualization", _) => new(L["Virtualization"], L["Physical hosts and their virtual machines, from Hyper-V hosts in the inventory, the vCenter and XCP-ng."],
            [
                L["Hyper-V hosts appear after their inventory scan; VMware and XCP-ng hosts after a synchronization (Settings, read-only account)."],
                L["Each virtual machine is matched to its inventoried computer by the BIOS UUID, otherwise by its name; expand a host to see its machines."],
                L["\"Inventoried VMs without a known host\" lists virtual machines no host reports – the licence calculation cannot place them."],
            ], L["virtualization-and-vcenter"]),
            ("run", _) => new(L["Remote command"], L["Runs a command or a short PowerShell script on several computers at once and shows the output live."],
            [
                L["\"Local System\" has full rights on the computer; \"Credentials user\" runs as the account of the credentials, with its own access to shares; \"Logged-on user\" runs in the session of whoever is signed in."],
                L["Nothing runs on computers that are offline; they show an error instead."],
                L["For anything you need more than once, build a package instead – it can be scheduled and repeated."],
            ], L["remote-command-and-remote-access"]),
            ("collections", _) => new(L["Collections"], L["Groups of computers that deployments, schedules, reports and alerts work on."],
            [
                L["Static collections hold the computers you pick; dynamic ones follow rules and update with every scan."],
                L["Rules combine software, hardware, security, updates, Active Directory and asset data; \"member of collection\" nests them."],
                L["A collection can carry a maintenance window; deployments with \"only within the maintenance window\" respect it."],
            ], L["collections-and-maintenance-windows"]),
            ("packages", true) => new(L["Package"], L["The steps a deployment runs on each computer, in order."],
            [
                L["\"Add step\" offers installation, command, PowerShell, files, registry, Windows feature, service, reboot, scan and more."],
                L["Upload the setup files under \"Files\"; installation steps pick them from there."],
                L["Commands, scripts and installations run as Local System, as the logged-on user or as the account of stored credentials – for example to read from a share."],
                L["Detection skips computers that already have the software; prerequisites run other packages first."],
                L["An administrator approves the package before operators and schedules may deploy it; changes withdraw the approval."],
            ], L["packages-and-steps"]),
            ("packages", false) => new(L["Packages"], L["Software and configuration you distribute, each as a list of steps."],
            [
                L["Create a package yourself, or import a ready-made one from the package library."],
                L["Open a package to edit its steps, files and detection, and to deploy it."],
                L["Only approved packages can be deployed by operators and schedules."],
            ], L["packages-and-steps"]),
            ("library", _) => new(L["Package library"], L["Ready-made packages of common programs, generated daily from the winget manifests."],
            [
                L["\"Import\" downloads the setup and creates a package with silent switches and detection."],
                L["Imported packages can follow new versions automatically, together with a dynamic \"… outdated\" collection."],
                L["A schedule \"package to its outdated collection\" keeps every computer current."],
            ], L["ready-made-packages"]),
            ("deployments", true) => new(L["Deployment"], L["The progress of one deployment, per computer and per step."],
            [
                L["Expand a computer to see the output of every step."],
                L["Waiting computers say why: offline, outside their maintenance window, rebooting, postponed by the user or waiting for the pilot group."],
                L["\"Cancel\" stops computers that have not started; failed ones can be retried."],
                L["A running computer that does not answer the cancellation within a few seconds (for example because it restarted during the job) is ended anyway, so the deployment no longer blocks an update."],
            ], L["deploying-a-package"]),
            ("deployments", false) => new(L["Deployments"], L["Every run of a package on a set of computers, newest first."],
            [
                L["\"Deploy package\" starts a new one; packages and the computer list offer the same."],
                L["Limits, a pilot group, Wake-on-LAN and maintenance windows are options of each deployment."],
            ], L["deploying-a-package"]),
            ("schedules", _) => new(L["Schedules"], L["Scans, deployments and report mails that run on their own."],
            [
                L["Required deployments give each member of a collection the package once, including computers that join later."],
                L["Monthly schedules can follow the patch day, e.g. three days after the second Tuesday."],
                L["The play button runs a schedule once right away."],
            ], L["schedules-and-required-deployments"]),
            ("software", _) => new(L["Software"], L["Every program found by the scans, counted across all computers."],
            [
                L["Select a program to see the computers and versions that have it."],
                L["\"Uninstall …\" removes it from those computers through a deployment."],
            ], L["software-and-apps"]),
            ("licenses", _) => new(L["Licences"], L["Owned licences compared with the installations the inventory counts."],
            [
                L["The name pattern decides which programs count, e.g. \"Microsoft Office*\"."],
                L["An alert rule \"A licence is exceeded\" reports when installations outgrow the owned licences."],
            ], L["licence-counting"]),
            ("licensing", _) => new(L["Microsoft licensing"], L["The Microsoft licences the inventory needs, compared with the licences you own – an estimate, not an audit statement."],
            [
                L["Windows Server is calculated per physical host: cores with the minimums, then Standard, Datacenter or per VM, whichever is cheaper."],
                L["Record the stock under \"Stock\" by hand or import it as CSV; Software Assurance allows licensing per VM."],
                L["\"Data gaps\" lists what could not be placed, e.g. VMs without a known host – the need may then be higher."],
                L["Hosts come from Hyper-V scans and the vCenter (page Virtualization); prices per pack decide the variant."],
            ], L["microsoft-licensing"]),
            ("updates", _) => new(L["Updates"], L["Updates that Windows reports as pending, per update and per computer."],
            [
                L["Select an update to see which computers miss it; \"Install …\" deploys it to them."],
                L["The list comes from the scans; computers that were not scanned recently may be out of date."],
            ], L["updates-and-patch-status"]),
            ("changes", _) => new(L["Changes"], L["What changed between two scans: software, hotfixes, services, local administrators, hardware and configuration."],
            [
                L["Search by computer, program or user; the same history is on each computer's \"History\" tab."],
            ], L["change-history"]),
            ("reports", _) => new(L["Reports"], L["Saved lists of computers, software, updates, deployments or changes."],
            [
                L["Open a report to view it, or export it as CSV, Excel or PDF."],
                L["The examples can be used as they are or as templates; a schedule can mail a report regularly."],
            ], L["saved-reports"]),
            ("credentials", _) => new(L["Credentials"], L["Accounts the server uses for agentless access to the computers."],
            [
                L["The account needs local administrator rights on the computers – usually a domain account added by group policy."],
                L["The default credential is used unless a computer names its own."],
                L["Passwords are stored encrypted and never shown again."],
            ], L["account-for-agentless-access"]),
            ("notifications", _) => new(L["Notifications"], L["Channels for e-mail and webhooks, and the rules that send messages through them."],
            [
                L["Add a channel first and send a test; then add alert rules that use it."],
                L["Alert rules report changes only – what already applies when a rule is created is the starting point."],
                L["Checks look at every computer and list what they find under Open problems; each problem is reported once, and again when it is resolved."],
                L["Checks also cover network devices, subnets and virtualization hosts; instead of right away, they can report once a day in one summary."],
            ], L["alerts-and-notification-channels"]),
            ("tokens", _) => new(L["API tokens"], L["Keys for scripts and other systems that use the REST API."],
            [
                L["A token has a role and acts with its rights; the secret is shown only once."],
                L["The interactive API documentation is at /api/docs."],
            ], L["api"]),
            ("search", _) => new(L["Search"], L["Finds computers and everything else in Inventory, grouped by type."],
            [
                L["Ctrl K jumps to the search field at the top from any page; Enter without a selected hit opens this page."],
                L["Computers are found by name, IP address (of every network adapter), logged-on or primary user, OU, serial number, asset data and plugin fields."],
                L["Several words must all match. * stands for any characters and then has to match the whole value, e.g. 10.0.1.* or *laptop*. An IP address also finds its subnet."],
                L["The chips narrow the hits to one type; the address keeps the search, so it can be bookmarked or shared."],
            ], L["global-search"]),
            ("audit", _) => new(L["Audit log"], L["Who signed in, ran something or changed something – with role and source."],
            [
                L["Filter by user, action, period and text; the CSV export takes the filter along."],
            ], L["audit-trail"]),
            ("settings", true) when chatEnabled && parts[1].Equals("ai-chat", StringComparison.OrdinalIgnoreCase) => new(L["AI chat"],
                L["A chat in the header that answers with the tools of the MCP server, through an AI endpoint of your choice."],
            [
                L["Questions and tool results go to the endpoint: choose one your organisation allows for this data."],
                L["The chat acts as the signed-in user: role, operator area and the MCP column on the Permissions page decide which tools it gets."],
                L["Actions that change something wait for a confirmation in the chat and appear in the audit log with the source AI chat."],
            ], L["ai-chat-own-ai-endpoint"]),
            ("settings", _) => new(L["Settings"], L["Server-wide options: transport, Active Directory, agents, maintenance window, updates and backup."],
            [
                L["Active Directory imports computers regularly; agents connect computers the server cannot reach."],
                L["Exclusions keep organizational units or name patterns out of the Active Directory import."],
                L["Computers that neither signed in to the domain nor were seen by the inventory for a set period are marked as presumably decommissioned."],
                L["Agentless access can be restricted to installing the agent, or switched off."],
                L["Under \"Reports\" the organization name and logo for the header of PDF reports are set."],
                L["Under \"HTTPS\" you choose the certificate of the server – self-signed, from the certificate store of the computer, a file, an upload or Let's Encrypt; a new one takes effect at once."],
            ], L["how-access-works"]),
            _ => new(L["Overview"], L["The state of all computers at a glance and what needs attention."],
            [
                L["\"Getting started\" lists the first steps until they are done."],
                L["\"Needs attention\" leads to the computers behind each number."],
                L["The trends show one value per day for the last 30 days."],
            ], L["overview-and-trends"]),
        };
    }
}

/// <summary>Verweise aus der Hilfe in die README des Repositorys, in der Sprache der Oberfläche.</summary>
public sealed class HelpDocs(string repository)
{
    public string Url(HelpTopic topic, System.Globalization.CultureInfo culture)
    {
        // README.md ist englisch, jede Übersetzung liegt als README.<sprache>.md daneben.
        var language = culture.TwoLetterISOLanguageName;
        var file = language == Languages.Source || !Languages.Available().Any(l => l.Code == language) ? "README.md" : $"README.{language}.md";
        var anchor = topic.Section;
        return $"https://github.com/{repository}/blob/main/{file}" + (string.IsNullOrEmpty(anchor) ? "" : "#" + Uri.EscapeDataString(anchor));
    }
}
