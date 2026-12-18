using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Inventory.Contracts;
using Inventory.Core.Model;
using Microsoft.Extensions.Localization;

namespace Inventory.Core.Pdq;

/// <summary>Ein PDQ-Deploy-Paket, übersetzt in ein Inventory-Paket (noch nicht gespeichert).</summary>
public sealed class PdqImportItem
{
    /// <summary>PackageId aus der PDQ-Datenbank; der XML-Export kennt keine.</summary>
    public long? PdqId { get; init; }
    /// <summary>Vollständiger PDQ-Pfad, z. B. Packages\Ordner\Name.</summary>
    public required string Path { get; init; }
    /// <summary>Ordner ohne Wurzel und Paketname, z. B. Ordner\Unterordner; leer = oberste Ebene.</summary>
    public required string Folder { get; init; }
    /// <summary>Installiert etwas (Install-Schritt, keine Deinstallation): nur dann lässt sich an der installierten Software prüfen, ob es noch gebraucht wird.</summary>
    public bool Installs { get; set; }
    /// <summary>Stammt aus der PDQ-Paketbibliothek.</summary>
    public bool Library { get; init; }
    public required Package Package { get; init; }
    public List<PdqNestedReference> Nested { get; } = [];
    public List<string> Warnings { get; } = [];
    /// <summary>Dateien aus dem PDQ-Repository, die beim Import in den Paketordner kopiert werden.</summary>
    public List<PdqFile> Files { get; } = [];
}

/// <summary><paramref name="Source"/> (Datei oder Ordner) landet unter <paramref name="RelativePath"/> im Paketordner.</summary>
public sealed record PdqFile(string Source, string RelativePath, bool Directory);

/// <summary>Schritt <see cref="StepIndex"/> führt ein anderes PDQ-Paket aus; <see cref="Target"/> ist nach dem Auflösen gesetzt.</summary>
public sealed class PdqNestedReference
{
    public int StepIndex { get; init; }
    public long? PackageId { get; init; }
    public required string Path { get; init; }
    public PdqImportItem? Target { get; set; }
}

/// <summary>Liest PDQ-Pakete im Aufbau des XML-Exports; der Datenbank-Leser erzeugt denselben Aufbau.</summary>
public static class PdqImporter
{
    public const string RepositoryVariable = "$(Repository)";

    /// <summary>
    /// Obergrenzen einer hochgeladenen Datei, geprüft vor dem Aufbau des Dokuments: Ein kleiner Export mit Millionen leerer
    /// Elemente belegte sonst ein Vielfaches seiner Größe. Echte Exporte haben einige Tausend Pakete.
    /// </summary>
    public const int MaxXmlNodes = 2_000_000, MaxPackages = 20_000;
    /// <summary>Höchste Schachtelungstiefe: XElement.Value läuft rekursiv durch den Inhalt und brächte bei tiefer Schachtelung den Stapel zum Überlaufen.</summary>
    public const int MaxXmlDepth = 256;
    /// <summary>Höchstlänge von $(Repository); jede Verwendung vervielfacht sie.</summary>
    public const int MaxRepositoryLength = 1024;
    /// <summary>Summe aller Texte nach dem Ersetzen von $(Repository), über alle Pakete.</summary>
    public const long MaxExpandedChars = 64L << 20;

    /// <summary>Die Package-Elemente eines XML-Exports (Datei-Export oder PDQDeploy ExportPackages).</summary>
    public static List<XElement> ReadXml(Stream xml, IStringLocalizer L)
    {
        if (!xml.CanSeek)
        {
            var buffer = new MemoryStream();
            xml.CopyTo(buffer);
            buffer.Position = 0;
            xml = buffer;
        }
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true };
        var start = xml.Position;
        using (var counter = XmlReader.Create(xml, settings))
        {
            // Tiefe des offenen Package-Elements: ein Paket im Paket (etwa in dessen Name) gibt es nur in einer präparierten Datei;
            // eingebettete Pakete verweisen per NestedPackageStep.
            var packageDepth = -1;
            for (long nodes = 0, packages = 0; counter.Read();)
            {
                if (++nodes > MaxXmlNodes || counter.Depth > MaxXmlDepth)
                    throw new InvalidDataException(L["The export is too large to import."]);
                if (counter.NodeType == XmlNodeType.EndElement && counter.Depth == packageDepth && counter.LocalName == "Package")
                    packageDepth = -1;
                else if (counter.NodeType == XmlNodeType.Element && counter.LocalName == "Package")
                {
                    if (packageDepth >= 0)
                        throw new InvalidDataException(L["Not an export file from PDQ Deploy."]);
                    if (++packages > MaxPackages)
                        throw new InvalidDataException(L["The export is too large to import."]);
                    if (!counter.IsEmptyElement)
                        packageDepth = counter.Depth;
                }
            }
        }
        xml.Position = start;
        using var reader = XmlReader.Create(xml, settings);
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException(L["The file is empty."]);
        if (root.Name.LocalName != "AdminArsenal.Export" || (string?)root.Attribute("Code") != "PDQDeploy")
            throw new InvalidDataException(L["Not an export file from PDQ Deploy."]);
        return root.Descendants("Package").ToList();
    }

    /// <summary>Übersetzt die Pakete und löst verschachtelte Pakete untereinander auf.</summary>
    /// <param name="repository">Wert von $(Repository), z. B. \\server\Repository; null = unbekannt.</param>
    /// <param name="copyToPackage">Installer und kopierte Dateien aus dem Repository in den Paketordner übernehmen statt von der Freigabe zu starten.</param>
    public static List<PdqImportItem> Map(IEnumerable<XElement> packages, string? repository, IStringLocalizer L, bool copyToPackage = false)
    {
        if (repository?.Length > MaxRepositoryLength)
            throw new InvalidDataException(L["The repository path is too long."]);
        var budget = new Budget(L);
        var items = packages.Select(p => MapPackage(p, repository?.TrimEnd('\\', '/'), L, copyToPackage && repository is not null, budget)).ToList();
        Resolve(items, L);
        return items;
    }

    private static void Resolve(List<PdqImportItem> items, IStringLocalizer L)
    {
        var byId = new Dictionary<long, PdqImportItem>();
        foreach (var item in items.Where(i => i.PdqId is not null))
            if (!byId.TryAdd(item.PdqId!.Value, item))
                throw new InvalidDataException(L["Package ID {0} appears more than once.", item.PdqId!.Value]);
        var byPath = items.GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
            foreach (var nested in item.Nested)
            {
                if (nested.PackageId is { } id && byId.TryGetValue(id, out var target))
                    nested.Target = target;
                // Mit Paket-IDs (Datenbank) gilt nur die ID: unter demselben Pfad kann inzwischen ein anderes Paket liegen.
                else if (byPath.TryGetValue(nested.Path, out var candidates) && candidates.Count == 1 && (byId.Count == 0 || nested.PackageId is null))
                    nested.Target = candidates[0];
                else
                    item.Warnings.Add(candidates is { Count: > 1 }
                        ? L["Nested package \"{0}\" is ambiguous; the step is dropped.", nested.Path]
                        : L["Nested package \"{0}\" is missing; the step is dropped.", nested.Path]);
            }
    }

    /// <summary>Zeichen nach dem Ersetzen von $(Repository), über alle Pakete eines Imports.</summary>
    private sealed class Budget(IStringLocalizer L)
    {
        private long _chars;

        public void Take(long chars)
        {
            if ((_chars += chars) > MaxExpandedChars)
                throw new InvalidDataException(L["The export is too large to import."]);
        }
    }

    private static PdqImportItem MapPackage(XElement p, string? repository, IStringLocalizer L, bool copyToPackage, Budget budget)
    {
        var path = V(p, "Path") ?? V(p, "Name") ?? "";
        var segments = path.Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var definition = p.Element("PackageDefinition") ?? new XElement("PackageDefinition");
        var item = new PdqImportItem
        {
            PdqId = long.TryParse(V(p, "PackageId"), out var id) ? id : null,
            Path = path,
            Folder = Package.ClampFolder(segments.Length > 2 ? segments[1..^1] : []) ?? "",
            Library = V(p, "LibraryPackageId") is not null,
            Package = new Package
            {
                Name = V(p, "Name") ?? (segments.Length > 0 ? segments[^1] : ""),
                Version = V(p, "Version"),
                Description = V(p, "Description"),
            },
        };
        if (segments.Length > 2 && item.Folder.Length < string.Join('\\', segments[1..^1]).Length)
            item.Warnings.Add(L["The folder is too deep or too long; it is shortened to \"{0}\".", item.Folder]);
        var context = new Context(L, item.Warnings, item.Files, copyToPackage, repository, V(definition, "RunAs"),
            B(definition, "UseCustomTimeout") && int.TryParse(V(definition, "Timeout"), out var minutes) ? minutes * 60 : null, budget);
        var packageConditions = definition.Element("Conditions")?.Elements("PackageStepCondition").ToList() ?? [];
        // Einmal je Paket, nicht je Schritt: sonst wüchse die Arbeit mit Bedingungen mal Schritte.
        var fromPackage = Collect(packageConditions, item.Package.Name, context);
        // Datei und Registry können sich durch die eigenen Schritte ändern; PDQ prüft sie nur einmal zu Beginn.
        if (packageConditions.Any(pc => (V(pc, "TypeName") == "Registry" && V(pc, "ConditionMode") is not ("None" or null))
                                        || (V(pc, "TypeName") == "File" && V(pc, "FileConditionMode") is not ("None" or null))))
            context.Warn(L["Package conditions on files or the registry are checked before every step, not once at the start; a step that changes them skips the following steps."]);

        var steps = definition.Element("Steps")?.Elements() ?? [];
        // PDQ führt Nachschritte zuletzt aus, auch nach einem Fehler; hier stehen sie nur am Ende.
        foreach (var s in steps.Where(s => !B(s, "IsPostStep")).Concat(steps.Where(s => B(s, "IsPostStep"))))
        {
            var type = V(s, "TypeName") ?? s.Name.LocalName.Replace("Step", "");
            var title = V(s, "Title") ?? type;
            if (V(s, "IsEnabled") is "false" or "0")
                continue;
            if (B(s, "IsPostStep"))
                context.Warn(context.L["\"{0}\": post step only runs at the end, not after a failure.", title]);

            var step = MapStep(s, type, title, context);
            if (step is null)
                continue;
            step.Name = title;
            step.RunAs = RunAs(V(s, "RunAs") ?? context.RunAs, title, context, step.RunAs);
            if (step.Type == StepType.FileCopy && step.RunAs == StepRunAs.LoggedOnUser)
                context.Warn(L["\"{0}\": file copies run as System; user paths such as %APPDATA% point to the System profile.", title]);
            // Installer brauchen oft länger als die allgemeinen zehn Minuten; die Oberfläche schlägt für sie eine Stunde vor.
            if (type == "Install")
                step.TimeoutSeconds = 3600;
            if (context.TimeoutSeconds is { } timeout)
                step.TimeoutSeconds = timeout;
            switch (V(s, "ErrorMode"))
            {
                case "Continue": step.ContinueOnError = true; break;
                case "StopDeploymentSuccess": context.Warn(context.L["\"{0}\": \"stop deployment with success\" does not exist; an error aborts.", title]); break;
            }
            step.Conditions = Conditions(fromPackage, s.Element("Conditions")?.Elements("PackageStepCondition") ?? [], title, context);
            // Paketbedingungen stecken in jedem Schritt: so gespeichert zählt jeder Schritt mit seiner ganzen Größe zum Budget.
            context.Budget.Take(JobJson.Serialize(step).Length);

            // Ein eigener Befehl kann auch deinstallieren (msiexec /x), ohne dass MsiOperation das sagt: dann nicht prüfbar.
            if (type == "Install" && V(s, "MsiOperation") != "Uninstall" && V(s, "CustomCommandLine") is null)
                item.Installs = true;
            // Beim Ausführen tritt das eingebettete Paket an die Stelle des Schritts; dessen eigene Einstellungen greifen nicht.
            if (type == "NestedPackage" && (step.Conditions is { IsEmpty: false } || step.ContinueOnError))
                context.Warn(context.L["\"{0}\": conditions and error handling of the nested package step are not applied; its steps run with their own.", title]);
            if (type == "NestedPackage")
                item.Nested.Add(new PdqNestedReference
                {
                    StepIndex = item.Package.Steps.Count,
                    PackageId = long.TryParse(V(s, "TargetPackageId") ?? V(s, "PackageId"), out var target) ? target : null,
                    Path = V(s, "TargetPackagePath") ?? V(s, "Path") ?? "",
                });
            item.Package.Steps.Add(new PackageStep { Order = item.Package.Steps.Count, Definition = step });
        }
        return item;
    }

    private sealed record Context(IStringLocalizer L, List<string> Warnings, List<PdqFile> Files, bool CopyToPackage, string? Repository, string? RunAs, int? TimeoutSeconds, Budget Budget)
    {
        public string Expand(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            if (text.Contains(RepositoryVariable, StringComparison.OrdinalIgnoreCase))
            {
                if (Repository is null)
                    Warn(L["{0} is not given: \"{1}\"", RepositoryVariable, text]);
                else
                {
                    // Vor dem Ersetzen zählen: viele kurze Verweise auf einen langen Pfad ergäben sonst ein Vielfaches der Datei.
                    Budget.Take(text.Length + (long)Regex.Matches(text, Regex.Escape(RepositoryVariable), RegexOptions.IgnoreCase).Count * Repository.Length);
                    text = text.Replace(RepositoryVariable, Repository, StringComparison.OrdinalIgnoreCase);
                }
            }
            foreach (Match variable in Regex.Matches(text, @"\$\([A-Za-z][A-Za-z0-9]*\)"))
                Warn(L["Variable {0} is not replaced.", variable.Value]);
            return text;
        }

        /// <summary>
        /// Pfad relativ zum Repository, wenn kopiert wird und die Datei darin liegt; sonst null. Ein Rest mit "..", "."
        /// leeren Ebenen oder ":" zählt als außerhalb: er könnte aus dem Repository oder später aus dem Paketordner führen.
        /// </summary>
        public string? Relative(string path)
        {
            if (!CopyToPackage || Repository is null || path.Length <= Repository.Length + 1 || !path.StartsWith(Repository, StringComparison.OrdinalIgnoreCase)
                || path[Repository.Length] is not ('\\' or '/'))
                return null;
            var relative = path[(Repository.Length + 1)..].Replace('/', '\\');
            return relative.Contains(':') || relative.Split('\\').Any(part => part is "" or "." or "..") ? null : relative;
        }

        /// <summary>
        /// Legt eine Datei für den Paketordner fest. Belegt schon eine andere Quelle denselben Zielpfad, gewinnt die erste,
        /// und es gibt eine Warnung (der flache Arbeitsordner von PDQ kennt solche Kollisionen auch).
        /// </summary>
        public void Stage(PdqFile file, string title)
        {
            if (Files.FirstOrDefault(f => f.RelativePath.Equals(file.RelativePath, StringComparison.OrdinalIgnoreCase) && f.Directory == file.Directory) is { } other)
            {
                if (!other.Source.Equals(file.Source, StringComparison.OrdinalIgnoreCase))
                    Warn(L["\"{0}\": {1} has the same name as a file of another step and is not copied.", title, file.Source]);
                return;
            }
            Files.Add(file);
        }

        /// <summary>Letzte Ebene eines Pfads mit "\" als Trenner, unabhängig vom Betriebssystem des Servers.</summary>
        public static string FileName(string relative) => relative[(relative.LastIndexOf('\\') + 1)..];

        private readonly HashSet<string> _warned = new(Warnings, StringComparer.Ordinal);

        /// <summary>Jede Warnung einmal; ihr Text zählt zum Budget, denn er kann Pfade und Titel aus dem Export enthalten.</summary>
        public void Warn(string warning)
        {
            if (!_warned.Add(warning))
                return;
            Budget.Take(warning.Length);
            Warnings.Add(warning);
        }
    }

    private static JobStep? MapStep(XElement s, string type, string title, Context c)
    {
        switch (type)
        {
            case "Install":
            {
                var command = c.Expand(V(s, "CustomCommandLine"));
                var file = c.Expand(V(s, "FileName"));
                // Diese Endungen startet der Install-Schritt des Runners selbst; die übrigen laufen weiter von der Freigabe.
                var extrasOutside = Files(s, c).Where(f => c.Relative(f) is null).ToList();
                if (command.Length == 0 && V(s, "MsiOperation") != "Uninstall" && c.Relative(file) is { } relative
                    && System.IO.Path.GetExtension(file).ToLowerInvariant() is ".msi" or ".msp" or ".msu" or ".exe" or ".bat" or ".cmd" or ".ps1")
                {
                    // Eine Zusatzdatei außerhalb des Repositorys erreicht den Paketordner nicht; dann bleibt alles auf der Freigabe.
                    if (extrasOutside.Count > 0)
                    {
                        c.Warn(c.L["\"{0}\": additional file {1} is outside the repository; the step runs from the share.", title, extrasOutside[0]]);
                        goto share;
                    }
                    // Der Runner startet den Installer in seinem Ordner; Zusatzdateien legt PDQ daneben, hier genauso.
                    var name = Context.FileName(relative);
                    var folder = relative[..^name.Length].TrimEnd('\\');
                    // Verweise auf mitkopierte Dateien (TRANSFORMS=\\server\Repository\x.mst) zeigen danach in den Ordner des Installers.
                    var arguments = c.Expand(V(s, "Parameters"));
                    foreach (var extra in Files(s, c))
                        arguments = ReplacePath(arguments, extra, Context.FileName(c.Relative(extra)!));
                    if (B(s, "IncludeDirectory") && folder.Length > 0)
                        arguments = ReplacePath(arguments, file[..^name.Length], "", prefix: true);
                    arguments = ReplacePath(arguments, file, name);
                    if (arguments.Contains(c.Repository!, StringComparison.OrdinalIgnoreCase))
                    {
                        c.Warn(c.L["\"{0}\": the parameters refer to other files on the share; the step runs from the share.", title]);
                        goto share;
                    }
                    string Beside(string fileName) => folder.Length == 0 ? fileName : folder + "\\" + fileName;
                    if (B(s, "IncludeDirectory") && folder.Length > 0)
                        c.Stage(new PdqFile(file[..^(name.Length + 1)], folder, true), title);
                    else
                    {
                        if (B(s, "IncludeDirectory"))
                            c.Warn(c.L["\"{0}\": the installer is in the top folder of the repository; only it is copied, not the whole repository.", title]);
                        c.Stage(new PdqFile(file, relative, false), title);
                    }
                    foreach (var extra in Files(s, c))
                        c.Stage(new PdqFile(extra, Beside(Context.FileName(c.Relative(extra)!)), false), title);
                    return new JobStep { Type = StepType.Install, File = relative, StartInFileFolder = true, Arguments = arguments, SuccessCodes = Codes(V(s, "SuccessCodes")) };
                }
                if (c.CopyToPackage && file.Length > 0 && c.Relative(file) is not null)
                    c.Warn(c.L["\"{0}\": still started from the share; this kind of installer is not copied.", title]);
                else if (c.CopyToPackage && file.Length > 0)
                    c.Warn(c.L["\"{0}\": {1} is outside the repository and stays on the share.", title, file]);
                share:
                var custom = command.Length > 0;
                // PDQ startet mit "Include Entire Directory" im Ordner des Installers; pushd erreicht das auch auf der Freigabe.
                var cut = file.Replace('/', '\\').LastIndexOf('\\');
                var folderOnShare = B(s, "IncludeDirectory") && cut > 0 ? file[..cut] : null;
                if (!string.IsNullOrEmpty(folderOnShare) && Files(s, c).Any())
                    c.Warn(c.L["\"{0}\": runs in the installer's folder on the share; additional files are copied to the job folder, not beside the installer.", title]);
                var pushd = string.IsNullOrEmpty(folderOnShare) ? "" : $"pushd \"{folderOnShare}\" && ";
                var files = Files(s, c).ToList();
                // Ein Skript sucht seine Zusatzdateien neben sich (%~dp0, $PSScriptRoot): dann läuft die Kopie im Schrittordner.
                var script = !custom && pushd.Length == 0 && files.Count > 0
                    && System.IO.Path.GetExtension(file).ToLowerInvariant() is ".bat" or ".cmd" or ".ps1";
                if (!custom)
                    command = InstallCommand(script ? file[(cut + 1)..] : file, c.Expand(V(s, "Parameters")), V(s, "MsiOperation") == "Uninstall", title, c);
                // Ein eigener Befehl wie "msiexec /i app.msi" erwartet den Installer im Arbeitsordner, wohin PDQ ihn kopiert.
                if ((custom || script) && file.Length > 0 && pushd.Length == 0)
                    files.Insert(0, file);
                // Wie der Install-Schritt des Runners: ohne eigene Angabe zählen auch "Neustart nötig" (3010, 1641) als Erfolg.
                var codes = Codes(V(s, "SuccessCodes"));
                return files.Count == 0
                    ? new JobStep { Type = StepType.Command, Script = pushd + command, SuccessCodes = codes.Count > 0 ? codes : [0, 3010, 1641] }
                    : new JobStep { Type = StepType.PowerShell, Script = BatchWrapper(pushd + command, files), SuccessCodes = codes.Count > 0 ? codes : [0, 3010, 1641] };
            }
            // Auch eine einzelne Zeile ist in PDQ eine Batchdatei: "for %%F in (...)" ginge mit cmd /c nicht.
            case "Command":
                return new JobStep { Type = StepType.PowerShell, Script = BatchWrapper(c.Expand(V(s, "Command")).Trim(), Files(s, c)), SuccessCodes = Codes(V(s, "SuccessCodes")) };
            case "PowerShell":
                if (!string.IsNullOrWhiteSpace(V(s, "CustomCommandLine")))
                    c.Warn(c.L["\"{0}\": custom PowerShell command line is ignored.", title]);
            {
                var script = c.Expand(V(s, "Script"));
                var files = Files(s, c).ToList();
                // Mit Zusatzdateien als eigene Skriptdatei neben ihnen: param(...) bleibt am Anfang, $PSScriptRoot findet sie.
                return new JobStep
                {
                    Type = StepType.PowerShell, SuccessCodes = Codes(V(s, "SuccessCodes")),
                    Script = files.Count == 0 ? script : InStepFolder(files, "pdq.ps1", script, "[Text.UTF8Encoding]::new($true)",
                        "& powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $script; exit $LASTEXITCODE"),
                };
            }
            case "FileCopy":
                return FileCopy(s, title, c);
            case "Sleep":
                return new JobStep { Type = StepType.Sleep, Seconds = int.TryParse(V(s, "Seconds"), out var seconds) ? seconds : 0 };
            case "Reboot":
                if (B(s, "ShutdownOnly"))
                    c.Warn(c.L["\"{0}\": shutdown instead of restart does not exist; the computer restarts.", title]);
                return new JobStep { Type = StepType.Reboot, Script = V(s, "Message") ?? "" };
            case "Message":
            {
                var wait = B(s, "WaitForUser") ? " /W" : "";
                var time = int.TryParse(V(s, "ShowForSeconds"), out var show) && show > 0 ? $" /TIME:{show}" : "";
                c.Warn(c.L["\"{0}\": message via msg.exe, which Windows Home does not have.", title]);
                return new JobStep { Type = StepType.PowerShell, Script = $"$ErrorActionPreference = 'Stop'\r\nmsg.exe *{time}{wait} {Quote(V(s, "Message") ?? "")}\r\nexit $LASTEXITCODE", RunAs = StepRunAs.System };
            }
            case "NestedPackage":
                return new JobStep { Type = StepType.Command };
            default:
                c.Warn(c.L["\"{0}\": step type {1} is not supported and is dropped.", title, type]);
                return null;
        }
    }

    /// <summary>Startet den Installer direkt aus dem Repository bzw. von der Freigabe; das Computerkonto braucht dort Leserechte.</summary>
    private static string InstallCommand(string file, string parameters, bool uninstall, string title, Context c)
    {
        var extra = string.IsNullOrWhiteSpace(parameters) ? "" : " " + parameters.Trim();
        var quoted = $"\"{file}\"";
        switch (System.IO.Path.GetExtension(file).ToLowerInvariant())
        {
            case ".msi": return $"msiexec.exe /{(uninstall ? "x" : "i")} {quoted} /qn /norestart{extra}";
            case ".msp": return $"msiexec.exe /p {quoted} /qn /norestart{extra}";
            case ".msu": return $"wusa.exe {quoted} /quiet /norestart{extra}";
            case ".bat" or ".cmd": return $"call {quoted}{extra}";
            case ".ps1": return $"powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File {quoted}{extra}";
            case ".reg": return $"reg.exe import {quoted}{extra}";
            case ".vbs": return $"cscript.exe //NoLogo {quoted}{extra}";
            case ".appx" or ".appxbundle" or ".msix" or ".msixbundle":
                c.Warn(c.L["\"{0}\": app package is provisioned for all users (Add-AppxProvisionedPackage).", title]);
                return $"powershell.exe -NoLogo -NoProfile -NonInteractive -Command \"Add-AppxProvisionedPackage -Online -PackagePath '{file.Replace("'", "''")}' -SkipLicense\"";
            default: return quoted + extra;
        }
    }

    /// <summary>PDQ führt Befehle als Batchdatei aus; cmd /c nimmt nur eine Zeile und kein %%F, daher schreibt PowerShell die Datei.</summary>
    internal static string BatchWrapper(string batch, IEnumerable<string>? files = null) =>
        InStepFolder(files ?? [], "pdq.cmd", batch, "[Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)",
            "& cmd.exe /d /c \"`\"$script`\"\"; exit $LASTEXITCODE");

    /// <summary>
    /// PDQ legt Befehl und Zusatzdateien in einen Ordner und startet dort. Hier ein eigener Ordner je Schritt im TEMP des
    /// ausführenden Kontos: Ein angemeldeter Benutzer darf den Jobordner des Runners nicht beschreiben, und %~dp0 bzw.
    /// $PSScriptRoot finden die Zusatzdateien neben dem Skript.
    /// </summary>
    private static string InStepFolder(IEnumerable<string> files, string name, string content, string encoding, string run) =>
        "$dir = Join-Path $env:TEMP ('pdq-' + [guid]::NewGuid())\r\n"
        + "New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null\r\n"
        + "try {\r\n"
        + string.Concat(files.Select(f => $"Copy-Item -LiteralPath {Quote(f)} -Destination $dir -Force -ErrorAction Stop\r\n"))
        // Eigener Name je Lauf: eine mitkopierte Datei namens pdq.cmd würde sonst überschrieben, und der Wrapper riefe sich selbst auf.
        + $"$script = Join-Path $dir ('pdq-' + [guid]::NewGuid().ToString('N') + '{System.IO.Path.GetExtension(name)}')\r\n"
        // Als Literal in einfachen Anführungszeichen, nicht als Here-String: ein '@ am Zeilenanfang im Inhalt beendete diesen sonst.
        + $"[IO.File]::WriteAllText($script, {Quote(content.Replace("\r\n", "\n").Replace("\n", "\r\n"))}, {encoding})\r\n"
        + "Push-Location -LiteralPath $dir\r\n"
        + run + "\r\n"
        + "} finally { Pop-Location -ErrorAction SilentlyContinue; Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }";

    /// <summary>
    /// Ersetzt <paramref name="path"/> nur als ganzen Pfad: davor Anfang, Leerraum, Anführungszeichen, "=", "," oder ";",
    /// danach dasselbe oder das Ende ("settings.mst.backup" ist eine andere Datei). Mit <paramref name="prefix"/> darf der Rest eines Pfads folgen.
    /// </summary>
    private static string ReplacePath(string text, string path, string with, bool prefix = false) =>
        Regex.Replace(text, @"(?<=^|[\s""'=,;])" + Regex.Escape(path) + (prefix ? "" : @"(?=$|[\s""',;])"), with.Replace("$", "$$"), RegexOptions.IgnoreCase);

    private static IEnumerable<string> Files(XElement s, Context c) =>
        (V(s, "Files") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c.Expand);

    private static JobStep FileCopy(XElement s, string title, Context c)
    {
        // Eine Laufwerkswurzel behält ihren Trenner: "C:" allein wäre das aktuelle Verzeichnis des Laufwerks.
        var source = c.Expand(V(s, "Source"));
        source = Regex.IsMatch(source, @"^[A-Za-z]:\\*$") ? source[..2] + "\\" : source.TrimEnd('\\');
        var target = c.Expand(V(s, "Target"));
        if (!B(s, "AllowOverwrite"))
            c.Warn(c.L["\"{0}\": existing files are overwritten.", title]);
        var relative = c.Relative(source);
        void WarnOutside()
        {
            if (c.CopyToPackage && source.Length > 0)
                c.Warn(c.L["\"{0}\": {1} is outside the repository and stays on the share.", title, source]);
        }
        if (V(s, "Mode") != "Folder")
        {
            if (relative is null)
            {
                WarnOutside();
                return new JobStep { Type = StepType.FileCopy, SourcePath = source, Destination = target.TrimEnd('\\') + "\\" };
            }
            c.Stage(new PdqFile(source, relative, false), title);
            return new JobStep { Type = StepType.FileCopy, File = relative, Destination = target.TrimEnd('\\') + "\\" };
        }
        if (B(s, "CopyAllFiles") && B(s, "IncludeSubFolders"))
        {
            if (relative is null)
            {
                WarnOutside();
                return new JobStep { Type = StepType.FileCopy, SourcePath = source, Destination = target };
            }
            c.Stage(new PdqFile(source, relative, true), title);
            return new JobStep { Type = StepType.FileCopy, File = relative, Destination = target };
        }

        // Muster oder ohne Unterordner kann FileCopy nicht. Copy-Item -Include -Recurse filterte schon die obersten Ordner weg;
        // daher alle Dateien aufzählen, nach Namen filtern und mit ihrem Pfad unterhalb der Quelle kopieren.
        if (relative is not null)
            c.Warn(c.L["\"{0}\": folder copy with file patterns still reads from the share; its files are not copied into the package.", title]);
        var patterns = B(s, "CopyAllFiles") ? ["*"]
            : (V(s, "FilePatternsText") ?? V(s, "FilePatterns") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new JobStep
        {
            Type = StepType.PowerShell,
            // Umgebungsvariablen wie %ProgramData% löst PDQ auf dem Ziel auf; PowerShell nimmt sie sonst wörtlich.
            // Die Länge der Quelle aus Get-Item: FullName der Dateien hat dieselbe Form, auch bei einer Laufwerkswurzel wie C:\.
            Script = $"$source = [Environment]::ExpandEnvironmentVariables({Quote(source)})\r\n"
                + "$prefix = (Get-Item -LiteralPath $source -Force -ErrorAction Stop).FullName.TrimEnd('\\').Length + 1\r\n"
                + $"$target = [Environment]::ExpandEnvironmentVariables({Quote(target)})\r\n"
                + $"$patterns = @({string.Join(", ", patterns.Select(Quote))})\r\n"
                + "New-Item -ItemType Directory -Force -Path $target -ErrorAction Stop | Out-Null\r\n"
                + $"Get-ChildItem -LiteralPath $source -File -Force -ErrorAction Stop{(B(s, "IncludeSubFolders") ? " -Recurse" : "")} | Where-Object {{ $name = $_.Name; $patterns | Where-Object {{ $name -like $_ }} }} | ForEach-Object {{\r\n"
                + "    $destination = Join-Path $target $_.FullName.Substring($prefix)\r\n"
                + "    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) -ErrorAction Stop | Out-Null\r\n"
                + "    Copy-Item -LiteralPath $_.FullName -Destination $destination -Force -ErrorAction Stop\r\n"
                + "}",
        };
    }

    private static StepRunAs RunAs(string? runAs, string title, Context c, StepRunAs fallback)
    {
        switch (runAs)
        {
            case "LoggedOnUser": return StepRunAs.LoggedOnUser;
            // Nicht gesetzt heißt in PDQ: Deploy-User, nicht System. Einmal je Paket melden, das betrifft fast jeden Schritt.
            case null:
                c.Warn(c.L["Ran as the deploy user in PDQ, here as System. Set credentials on the steps if needed."]);
                return fallback;
            case "Admin" or "AdminOnDesktop":
                c.Warn(c.L["\"{0}\": ran as the deploy user in PDQ, here as System. Set credentials on the step if needed.", title]);
                return StepRunAs.System;
            case "LocalSystem": return StepRunAs.System;
            default: return fallback;
        }
    }

    private static readonly (string Name, string Version, bool Server)[] OsVersions =
    [
        ("WindowsVista", "6.0", false), ("Server2008", "6.0", true),
        ("Windows7", "6.1", false), ("Server2008R2", "6.1", true),
        ("Windows8", "6.2", false), ("Server2012", "6.2", true),
        ("Windows81", "6.3", false), ("Server2012R2", "6.3", true),
        ("Windows10", "10.0", false), ("Server2016", "10.0.14393", true), ("Server2019", "10.0.17763", true),
        ("Server2022", "10.0.20348", true), ("Windows11", "10.0.22000", false), ("Server2025", "10.0.26100", true),
    ];

    /// <summary>Jede Art Bedingung fasst nur einen Wert; mehrere (zwei Registry-Schlüssel, zwei Dateien) müssten alle gelten.</summary>
    private static StepConditions Collect(IEnumerable<XElement> conditions, string title, Context c)
    {
        var collected = new StepConditions();
        foreach (var condition in conditions)
        {
            var one = new StepConditions();
            Apply(one, condition, title, c);
            Merge(collected, one, name => c.Warn(c.L["\"{0}\": condition {1} appears more than once; only the first is checked.", title, name]));
        }
        return collected;
    }

    private static StepConditions? Conditions(StepConditions fromPackage, IEnumerable<XElement> step, string title, Context c)
    {
        var result = Collect(step, title, c);
        // Paketweite Bedingungen gelten zusätzlich; nennen beide dasselbe, gilt die des Schritts.
        Merge(result, fromPackage, name => c.Warn(c.L["\"{0}\": condition {1} is set on the package and the step; the step wins.", title, name]));
        return result.IsEmpty ? null : result;
    }

    /// <summary>Übernimmt die gesetzten Bedingungen aus <paramref name="source"/>, wo <paramref name="target"/> noch keine hat; sonst meldet es <paramref name="conflict"/>.</summary>
    private static void Merge(StepConditions target, StepConditions source, Action<string> conflict)
    {
        foreach (var property in typeof(StepConditions).GetProperties().Where(p => p.CanWrite))
        {
            var value = property.GetValue(source);
            if (value is null)
                continue;
            var existing = property.GetValue(target);
            if (existing is null)
                property.SetValue(target, value);
            else if (!Equals(existing, value))
                conflict(property.Name);
        }
    }

    private static void Apply(StepConditions target, XElement condition, string title, Context c)
    {
        switch (V(condition, "TypeName"))
        {
            case "OperatingSystem":
                target.Architecture = V(condition, "Architecture") switch { "Bits64" => "x64", "Bits32" => "x86", _ => null };
                var names = (V(condition, "Version") ?? "All").Split(',', StringSplitOptions.TrimEntries);
                if (names.Any(n => n is "All" or ""))
                    break;
                // shortcut: nur ein Versionsbereich; Client und Server teilen sich Versionsnummern und lassen sich nicht trennen.
                // Der Bereich umfasst alle gewählten Systeme, Client wie Server. Obergrenze je Art das nächste nicht gewählte
                // System über dem höchsten gewählten; die höhere der beiden, damit kein gewähltes System herausfällt.
                var selected = OsVersions.Where(o => names.Contains(o.Name)).ToList();
                // Ein System, das PDQ neuer kennt als diese Liste, fiele sonst still aus der Bedingung.
                var unknown = names.Where(n => OsVersions.All(o => o.Name != n)).ToList();
                if (selected.Count == 0)
                {
                    c.Warn(c.L["\"{0}\": operating systems \"{1}\" are unknown; the condition is dropped and the step runs on every operating system.", title, string.Join(", ", names)]);
                    break;
                }
                if (unknown.Count > 0)
                    c.Warn(c.L["\"{0}\": unknown operating systems \"{1}\" are not part of the version range.", title, string.Join(", ", unknown)]);
                var lowest = selected.MinBy(o => Version.Parse(o.Version));
                target.MinOsVersion = lowest.Version == "6.0" ? null : lowest.Version;
                var bounds = selected.GroupBy(o => o.Server).Select(kind =>
                {
                    var highest = kind.Max(o => Version.Parse(o.Version))!;
                    // Min über eine Klasse: null ohne höheres System (offener Bereich), keine Ausnahme.
                    return OsVersions.Where(o => o.Server == kind.Key && Version.Parse(o.Version) > highest).Select(o => Version.Parse(o.Version)).Min();
                }).ToList();
                target.BelowOsVersion = bounds.Any(b => b is null) ? null : bounds.Max()!.ToString();
                c.Warn(c.L["\"{0}\": operating systems \"{1}\" taken over as a version range; client and server are not distinguished.", title, string.Join(", ", names)]);
                break;
            case "LoggedOnUser":
                switch (V(condition, "IsUserLoggedOn"))
                {
                    case "AlwaysRun" or null: break;
                    case "LoggedOnUser": target.UserLoggedOn = true; break;
                    case var other: c.Warn(c.L["\"{0}\": logged-on user condition \"{1}\" is dropped.", title, other]); break;
                }
                break;
            case "Collection":
                if (V(condition, "ConditionMode") is not ("None" or null))
                    c.Warn(c.L["\"{0}\": PDQ Inventory collection condition \"{1}\" is dropped.", title, V(condition, "InventoryCollectionName") ?? ""]);
                break;
            case "Registry":
                var mode = V(condition, "ConditionMode");
                if (mode is "None" or null)
                    break;
                var key = Regex.Replace(V(condition, "Key") ?? "", @"^(Computer\\)?HKEY_[A-Z_]+\\", "", RegexOptions.IgnoreCase);
                // Der Runner läuft als System und prüft HKEY_CURRENT_USER nicht; die Bedingung entfällt lieber, als stets falsch zu sein.
                if (V(condition, "Hive") == "HKEY_CURRENT_USER" || Regex.IsMatch(V(condition, "Key") ?? "", @"^(Computer\\)?HKEY_CURRENT_USER\\", RegexOptions.IgnoreCase))
                {
                    c.Warn(c.L["\"{0}\": registry condition on HKEY_CURRENT_USER is dropped.", title]);
                    break;
                }
                var hive = V(condition, "Hive") switch { "HKEY_CLASSES_ROOT" => "HKCR", "HKEY_USERS" => "HKU", _ => "HKLM" };
                var valueName = V(condition, "ValueName");
                // Ein Wertvergleich setzt den Schlüssel voraus; nur DoesNotExist prüft auf Fehlen.
                if (mode == "DoesNotExist") target.RegistryKeyMissing = $"{hive}\\{key}";
                else if (mode == "Exists" || !string.IsNullOrEmpty(valueName)) target.RegistryKeyExists = $"{hive}\\{key}";
                else
                {
                    c.Warn(c.L["\"{0}\": registry condition mode \"{1}\" is unknown and dropped.", title, mode]);
                    break;
                }
                if (!string.IsNullOrEmpty(valueName))
                    c.Warn(c.L["\"{0}\": registry value \"{1}\" is not compared, only the key is checked.", title, V(condition, "ValueName")!]);
                if (B(condition, "MatchToWow6432"))
                    c.Warn(c.L["\"{0}\": registry condition checks the 64-bit view instead of WOW6432Node.", title]);
                break;
            case "File":
                var fileMode = V(condition, "FileConditionMode");
                if (fileMode is "None" or null)
                    break;
                var file = System.IO.Path.Combine(c.Expand(V(condition, "Directory")), V(condition, "Filename") ?? "");
                if (fileMode == "Exists") target.FileExists = file; else target.FileMissing = file;
                if (V(condition, "FileVersionCompare") is not ("NoMatch" or null) || V(condition, "ProductVersionCompare") is not ("NoMatch" or null) || B(condition, "IncludeSubDirectories"))
                    c.Warn(c.L["\"{0}\": file condition only checks whether {1} exists.", title, file]);
                break;
            case "PowerShellVersion":
                if (V(condition, "Version") is not ("All" or null))
                    c.Warn(c.L["\"{0}\": PowerShell version condition is dropped.", title]);
                break;
            case var other:
                c.Warn(c.L["\"{0}\": condition {1} is not supported and is dropped.", title, other ?? ""]);
                break;
        }
    }

    private static List<int> Codes(string? codes) =>
        (codes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(code => int.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? (int?)value : null)
            .OfType<int>().ToList();

    /// <summary>PowerShell-Literal in einfachen Anführungszeichen; PowerShell zählt auch typografische (‘ ’ ‚ ‛) als solche.</summary>
    internal static string Quote(string text) => "'" + Regex.Replace(text, "['\u2018\u2019\u201A\u201B]", "$0$0") + "'";

    /// <summary>Wert eines Kindelements: Text oder Attribut value; leer und "null" gelten als nicht gesetzt.</summary>
    internal static string? V(XElement e, string name)
    {
        var child = e.Element(name);
        var value = child?.Attribute("value")?.Value ?? child?.Value;
        return string.IsNullOrEmpty(value) || value == "null" ? null : value;
    }

    private static bool B(XElement e, string name) => V(e, name) is "true" or "1";
}
