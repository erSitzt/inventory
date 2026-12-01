using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Inventory.Contracts;
using Microsoft.Win32;

namespace Inventory.Runner
{
    /// <summary>Protokolldateien dieses Rechners (<see cref="StepType.LogFiles"/>); die Arbeit macht <see cref="LogFileReader"/>.</summary>
    internal static class LogFileStep
    {
        public static LogData Run(LogQuery query) => LogFileReader.Execute(query, new LogPathContext
        {
            ExpandEnvironment = Environment.ExpandEnvironmentVariables,
            UserProfiles = UserProfiles,
            IisLogDirectories = IisLogDirectories,
        });

        public static string Describe(LogQuery query, LogData data)
        {
            var summary = query.Action switch
            {
                LogAction.List => $"{data.Files.Count} Dateien gefunden",
                LogAction.Read => $"{data.Lines.Count} Zeilen gelesen",
                _ => $"{data.Lines.Count(l => l.Hit)} Treffer in {data.Files.Count} Dateien",
            };
            return string.Join(Environment.NewLine, new[] { summary + (data.Truncated ? " (gekürzt)" : "") }.Concat(data.Warnings));
        }

        /// <summary>Profilordner der Benutzerkonten (lokal und Domäne), ohne die Dienstkonten.</summary>
        private static IEnumerable<string> UserProfiles()
        {
            var result = new List<string>();
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var list = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
            {
                if (list is null)
                    return result;
                foreach (var sid in list.GetSubKeyNames().Where(s => s.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase)))
                {
                    using (var key = list.OpenSubKey(sid))
                    {
                        if (key?.GetValue("ProfileImagePath") is string path && Directory.Exists(Environment.ExpandEnvironmentVariables(path)))
                            result.Add(Environment.ExpandEnvironmentVariables(path));
                    }
                }
            }
            return result;
        }

        /// <summary>Logordner der IIS-Sites; ohne IIS oder bei unlesbarer Konfiguration keine.</summary>
        private static IEnumerable<string> IisLogDirectories()
        {
            var config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "inetsrv", "config", "applicationHost.config");
            try
            {
                return File.Exists(config) ? IisConfig.LogDirectories(File.ReadAllText(config)).Select(Environment.ExpandEnvironmentVariables).ToList() : new List<string>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
            {
                return new List<string>();
            }
        }
    }
}
