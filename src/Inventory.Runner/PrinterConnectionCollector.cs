using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Inventory.Contracts;
using Microsoft.Win32;

namespace Inventory.Runner
{
    /// <summary>
    /// Netzwerkdrucker der Benutzer und ob eine Gruppenrichtlinie sie zuweist. Die Verbindungen stehen in der Registry des
    /// jeweiligen Benutzers und sind wie die Software pro Benutzer nur lesbar, solange sein Profil geladen ist. An der Verbindung
    /// selbst ist die Herkunft nicht zu erkennen; Windows führt aber lokal Buch, was die Richtlinien zuweisen. Alles kommt vom
    /// Rechner selbst, das Netzwerk (SYSVOL) wird nicht gefragt: Unterwegs ohne VPN wartete der Scan dort nur.
    /// </summary>
    internal static class PrinterConnectionCollector
    {
        private const string DeployedKey = @"Software\Policies\Microsoft\Windows NT\Printers\PushedPrinterConnectionStore";
        private const string PolicyStateKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Group Policy\State";
        private const long MaxFileBytes = 1024 * 1024;

        /// <param name="data">Mit gelesenen Benutzerprofilen, für die Namen.</param>
        public static List<PrinterConnectionItem> Read(InventoryData data)
        {
            var result = new List<PrinterConnectionItem>();
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64))
            {
                // Was einem Rechner bereitgestellt wird, verbindet Windows bei jedem, der sich dort anmeldet.
                var forComputer = Deployed(hklm, DeployedKey);
                var computerPolicies = Policies(hklm, "Machine");
                foreach (var sid in users.GetSubKeyNames().Where(UserSids.IsUserHive))
                {
                    var paths = SubKeys(users, sid + @"\Printers\Connections").Select(PrinterConnections.PathOf).Where(p => p != null).Select(p => p!).ToList();
                    if (paths.Count == 0)
                        continue;
                    var policies = Policies(hklm, sid);
                    var deployed = Deployed(users, sid + "\\" + DeployedKey).Concat(forComputer).ToList();
                    var preferences = Preferences(sid, policies, data.Warnings);
                    var defaultPrinter = PrinterConnections.DefaultOf(Value(users, sid + @"\Software\Microsoft\Windows NT\CurrentVersion\Windows", "Device"));
                    var userName = data.UserProfiles?.FirstOrDefault(p => string.Equals(p.Sid, sid, StringComparison.OrdinalIgnoreCase))?.Name;
                    foreach (var path in paths)
                    {
                        var item = new PrinterConnectionItem { Path = path, UserSid = sid, UserName = userName, Default = PrinterConnections.Same(path, defaultPrinter) };
                        var gpo = PolicyOf(path, deployed);
                        if (gpo != null)
                            item.Origin = PrinterOrigin.DeployedPrinters;
                        else if ((gpo = PolicyOf(path, preferences)) != null)
                            item.Origin = PrinterOrigin.Preferences;
                        if (gpo != null)
                            item.GpoName = policies.TryGetValue(gpo, out var name) || computerPolicies.TryGetValue(gpo, out name) ? name : gpo;
                        result.Add(item);
                    }
                }
            }
            return result.OrderBy(p => p.UserName ?? p.UserSid, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string? PolicyOf(string path, List<(string Path, string Gpo)> assigned) =>
            PrinterConnections.Match(path, assigned.Select(a => a.Path)) is { } match
                ? assigned.First(a => string.Equals(a.Path, match, StringComparison.OrdinalIgnoreCase)).Gpo : null;

        /// <summary>"Bereitgestellte Drucker": je Drucker ein Schlüssel unter dem Satz, den Windows zuletzt angewendet hat.</summary>
        private static List<(string Path, string Gpo)> Deployed(RegistryKey hive, string key)
        {
            var result = new List<(string, string)>();
            var active = Value(hive, key, "Active Path");
            if (string.IsNullOrEmpty(active))
                return result;
            var set = key + "\\" + active;
            foreach (var id in SubKeys(hive, set))
            {
                if (Value(hive, set + "\\" + id, "uNCName") is { } path && Value(hive, set + "\\" + id, "GPOCN") is { } gpo)
                    result.Add((path, gpo));
            }
            return result;
        }

        /// <summary>Die zuletzt angewendeten Richtlinien eines Benutzers (SID) oder des Rechners ("Machine"): GUID und Name.</summary>
        private static Dictionary<string, string> Policies(RegistryKey hklm, string owner)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in new[] { "GPO-List", "Loopback-GPO-List" })
            {
                var key = PolicyStateKey + "\\" + owner + "\\" + list;
                foreach (var index in SubKeys(hklm, key))
                {
                    if (Value(hklm, key + "\\" + index, "GPOID") is { } id && Value(hklm, key + "\\" + index, "DisplayName") is { } name)
                        result[id] = name;
                }
            }
            return result;
        }

        /// <summary>
        /// Drucker aus Gruppenrichtlinieneinstellungen: aus dem Richtlinien-Cache des Benutzers und aus dem Verlauf, den Windows für
        /// "Element entfernen, wenn es nicht mehr angewendet wird" führt. Beides kann ältere Richtlinien enthalten, darum zählen nur
        /// die, die für den Benutzer zuletzt galten.
        /// </summary>
        private static List<(string Path, string Gpo)> Preferences(string sid, Dictionary<string, string> applied, List<string> warnings)
        {
            var result = new List<(string, string)>();
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft");
            var cached = Folders(Path.Combine(root, "GroupPolicy", "Users", sid, "DataStore")).SelectMany(n => Folders(Path.Combine(n, "SysVol")))
                .SelectMany(domain => Folders(Path.Combine(domain, "Policies"))).Select(gpo => (Gpo: Path.GetFileName(gpo), Folder: Path.Combine(gpo, "User")));
            var history = Folders(Path.Combine(root, "Group Policy", "History")).Select(gpo => (Gpo: Path.GetFileName(gpo), Folder: Path.Combine(gpo, sid)));
            foreach (var (gpo, folder) in cached.Concat(history).Where(f => applied.ContainsKey(f.Gpo)))
            {
                var file = new FileInfo(Path.Combine(folder, "Preferences", "Printers", "Printers.xml"));
                if (!file.Exists || file.Length > MaxFileBytes)
                    continue;
                try
                {
                    using (var reader = file.OpenText())
                        result.AddRange(PrinterConnections.PreferencePaths(reader).Select(p => (p, gpo)));
                }
                catch (Exception ex)
                {
                    warnings.Add($"Druckerverbindungen: {gpo}: {ex.Message}");
                }
            }
            return result;
        }

        private static IEnumerable<string> Folders(string path) => Directory.Exists(path) ? Directory.GetDirectories(path) : Enumerable.Empty<string>();

        private static string[] SubKeys(RegistryKey hive, string path)
        {
            using (var key = hive.OpenSubKey(path))
                return key?.GetSubKeyNames() ?? new string[0];
        }

        private static string? Value(RegistryKey hive, string path, string name)
        {
            using (var key = hive.OpenSubKey(path))
                return key?.GetValue(name) as string;
        }
    }
}
