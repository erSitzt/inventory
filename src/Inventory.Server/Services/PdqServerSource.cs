using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Data.Services;
using Inventory.Remoting.Smb;
using Microsoft.Extensions.Localization;

namespace Inventory.Server.Services;

public enum PdqProduct { Deploy, Inventory }

/// <summary>
/// Holt die neueste Datenbank-Sicherung von PDQ Deploy oder PDQ Inventory über die Freigabe C$ des PDQ-Servers, mit
/// hinterlegten Zugangsdaten. Die laufende Database.db bleibt unberührt: PDQ hält sie gesperrt, und ein Teil ihres
/// Inhalts steht noch in Nebendateien.
/// </summary>
public sealed class PdqServerSource(IServiceProvider services, CredentialService credentials, IStringLocalizer<SharedResource> L)
{
    public sealed record Fetched(string Path, string FileName, DateTime ModifiedUtc);

    public static bool Supported => OperatingSystem.IsWindows();

    /// <summary>Ab diesem Alter warnt der Import: PDQ sichert nur nach Zeitplan, Änderungen danach fehlen.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(7);

    /// <summary>Größer darf weder die geholte Sicherung noch die entpackte Datenbank sein (wie beim Hochladen).</summary>
    public const long MaxBytes = 1L << 30;

    /// <summary>
    /// Die zu durchsuchenden Ordner als UNC-Pfade: der angegebene Ordner (lokaler Pfad auf dem PDQ-Server, wie PDQ ihn
    /// unter Preferences › Database zeigt), danach der Standardordner. Null, wenn der Ordner kein lokaler Pfad ist.
    /// </summary>
    public static string[]? BackupFolders(string host, PdqProduct product, string? folder)
    {
        var standard = $@"\\{host}\C$\ProgramData\Admin Arsenal\{(product == PdqProduct.Deploy ? "PDQ Deploy" : "PDQ Inventory")}\Backups";
        folder = folder?.Trim().TrimEnd('\\');
        if (string.IsNullOrEmpty(folder))
            return [standard];
        // Nur Laufwerk:\Pfad, damit niemand über die Eingabe einen anderen Rechner oder ".." erreicht.
        if (folder.Length < 2 || !char.IsAsciiLetter(folder[0]) || folder[1] != ':' || (folder.Length > 2 && folder[2] != '\\')
            || folder.IndexOfAny(['/', '*', '?', '"', '<', '>', '|'], 2) >= 0 || folder.IndexOf(':', 2) >= 0 || folder.Split('\\').Contains(".."))
            return null;
        var unc = $@"\\{host}\{folder[0]}${folder[2..]}";
        return unc.Equals(standard, StringComparison.OrdinalIgnoreCase) ? [standard] : [unc, standard];
    }

    /// <summary>
    /// Nur ein Rechnername, kein Pfad: der Rest des Pfads ist fest. "." und ".." ergäben \\.\C$… bzw. \\..\C$…, den
    /// Geräte-Namensraum des Inventory-Servers statt des PDQ-Servers.
    /// </summary>
    public static bool IsHostName(string host) =>
        host.Length > 0 && host.Trim('.').Length > 0 && host.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|', ' ']) < 0;

    /// <summary>Kopiert die neueste Sicherung in eine temporäre Datei; der Aufrufer löscht sie.</summary>
    public async Task<Fetched> FetchAsync(string host, int credentialId, PdqProduct product, string? folder = null, CancellationToken ct = default)
    {
        if (!Supported || services.GetService<SmbServiceTransport>() is not { } smb)
            throw new InvalidOperationException(L["Fetching from the PDQ server needs an Inventory server running on Windows. Upload the file instead."]);
        host = host.Trim().TrimStart('\\');
        if (!IsHostName(host))
            throw new InvalidOperationException(L["Enter only the name of the PDQ server."]);
        var credential = await credentials.GetAsync(credentialId, ct) ?? throw new InvalidOperationException(L["The chosen credentials no longer exist."]);
        var folders = BackupFolders(host, product, folder) ?? throw new InvalidOperationException(L["Enter the backup folder as a local path on the PDQ server, for example D:\\PDQ\\Backups."]);
        var name = product == PdqProduct.Deploy ? "PDQ Deploy" : "PDQ Inventory";
        var prefix = product == PdqProduct.Deploy ? "PDQDeploy-" : "PDQInventory-";
        var id = Guid.NewGuid().ToString("N");
        var target = Path.Combine(Path.GetTempPath(), $"pdq-{id}.db");
        var work = Path.Combine(Path.GetTempPath(), $"pdq-{id}-pack");

        try
        {
            // PDQ komprimiert Sicherungen standardmäßig (.db.cab, ältere Versionen .db.gz).
            var (copy, fileName, modified) = await smb.RunAsAsync(new RemoteTarget(host, credential), () =>
            {
                var backups = new List<FileInfo>();
                string? unreadable = null;
                for (var i = 0; i < folders.Length; i++)
                {
                    try
                    {
                        backups.AddRange(new DirectoryInfo(folders[i]).GetFiles(prefix + "*"));
                    }
                    // Der angegebene Ordner zählt nur, wenn auch der Standardordner nichts liefert; fehlt dieser, ist das normal.
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        if (i == 0)
                            unreadable = L["{0} cannot be read: {1}", folders[i], e.Message];
                    }
                }
                var newest = backups.Where(f => f.Name.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || IsPacked(f.Name)).MaxBy(f => f.LastWriteTimeUtc);
                if (newest is null)
                    throw new InvalidOperationException(unreadable ?? L["{0} contains no backup of {1}. Create one in {1} (Preferences › Database) or upload the file.", folders[0], name]);
                if (newest.Length > MaxBytes)
                    throw new InvalidOperationException(L["The backup {0} is larger than {1} MB.", newest.Name, MaxBytes >> 20]);
                Directory.CreateDirectory(work);
                var local = Path.Combine(work, "backup" + Path.GetExtension(newest.Name));
                newest.CopyTo(local, overwrite: true);
                return (local, newest.Name, newest.LastWriteTimeUtc);
            }, ct);

            if (IsPacked(fileName))
            {
                await UnpackAsync(copy, target, ct);
                fileName = fileName[..fileName.LastIndexOf('.')];
            }
            else
            {
                File.Move(copy, target, overwrite: true);
            }
            return new Fetched(target, fileName, modified);
        }
        catch
        {
            PdqDatabaseReader.DeleteCopy(target);
            throw;
        }
        finally
        {
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
        }
    }

    private static bool IsPacked(string name) =>
        name.EndsWith(".db.cab", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".db.gz", StringComparison.OrdinalIgnoreCase);

    private async Task UnpackAsync(string packed, string target, CancellationToken ct)
    {
        if (packed.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        {
            await GunzipAsync(packed, target, MaxBytes, L["The backup is larger than {0} MB when unpacked.", MaxBytes >> 20], ct);
            return;
        }
        // Die Größe steht unkomprimiert im Kopf des Archivs; so wird nichts Übergroßes erst entpackt.
        if (CabUnpackedSize(packed) is not { } size || size > MaxBytes)
            throw new InvalidOperationException(L["The backup is larger than {0} MB when unpacked.", MaxBytes >> 20]);
        // CAB entpackt Windows selbst (expand.exe); der Inhalt ist die eine .db-Datei.
        var folder = Path.Combine(Path.GetDirectoryName(packed)!, "unpacked");
        Directory.CreateDirectory(folder);
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "expand.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in new[] { packed, "-F:*", folder })
            start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException(L["The backup could not be unpacked."]);
        // Beide Ausgaben gleichzeitig lesen: ein volles, ungelesenes Rohr hielte expand.exe an.
        var output2 = process.StandardOutput.ReadToEndAsync(ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var message = string.Join(" ", new[] { await output2, await errors }.Select(t => t.Trim()).Where(t => t.Length > 0));
        // expand.exe benennt die Datei nach dem Archiv (backup.cab), nicht nach ihrem Namen darin; es ist die einzige.
        var database = Directory.GetFiles(folder).MaxBy(f => new FileInfo(f).Length);
        if (process.ExitCode != 0 || database is null)
            throw new InvalidOperationException(L["The backup could not be unpacked: {0}", message]);
        File.Move(database, target, overwrite: true);
    }

    /// <summary>Entpackt eine .gz-Datei und bricht ab, sobald mehr als <paramref name="maxBytes"/> herauskämen.</summary>
    internal static async Task GunzipAsync(string packed, string target, long maxBytes, string tooLarge, CancellationToken ct)
    {
        await using var input = new System.IO.Compression.GZipStream(File.OpenRead(packed), System.IO.Compression.CompressionMode.Decompress);
        await using var output = File.Create(target);
        var buffer = new byte[81920];
        for (int read; (read = await input.ReadAsync(buffer, ct)) > 0;)
        {
            if (output.Length + read > maxBytes)
                throw new InvalidOperationException(tooLarge);
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
        }
    }

    /// <summary>
    /// Summe der unkomprimierten Größen aller Dateien im CAB-Kopf (CFHEADER: "MSCF", coffFiles bei 16, cFiles bei 28;
    /// je CFFILE cbFile, 16 feste Bytes und ein mit 0 endender Name); null, wenn es kein CAB ist.
    /// </summary>
    internal static long? CabUnpackedSize(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (reader.BaseStream.Length < 36 || reader.ReadUInt32() != 0x4643534D)
            return null;
        reader.BaseStream.Position = 16;
        var offset = reader.ReadUInt32();
        reader.BaseStream.Position = 28;
        var count = reader.ReadUInt16();
        if (offset >= reader.BaseStream.Length)
            return null;
        reader.BaseStream.Position = offset;
        long total = 0;
        try
        {
            for (var i = 0; i < count; i++)
            {
                total += reader.ReadUInt32();
                reader.BaseStream.Position += 12;
                for (var n = 0; reader.ReadByte() != 0; n++)
                    if (n > 256)
                        return null;
            }
        }
        catch (EndOfStreamException)
        {
            return null;
        }
        return total;
    }
}
