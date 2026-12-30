using Inventory.Server.Services;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Localization;

namespace Inventory.Server.Api;

public static class ComputerEndpoints
{
    public sealed record ComputerDto(int Id, string Name, string? Description, string? IpAddress, bool IsOnline,
        DateTime? LastSeenUtc, DateTime? LastScanUtc, string? LastScanError, TransportKind? Transport, int? CredentialId,
        string? ReportedName, string? ReverseDnsName, bool NameMismatch, string? OsName, string? OsVersion, string? Manufacturer, string? Model, string? SerialNumber, long? MemoryBytes, string? LoggedOnUser,
        string? PrimaryUser = null, string? Owner = null, string? Location = null, string? CostCenter = null, string? InventoryNumber = null,
        DateOnly? PurchaseDate = null, DateOnly? WarrantyUntil = null, string? Tags = null, string? Notes = null, string? WakeMac = null, string? DnsName = null,
        IReadOnlyDictionary<string, string>? CustomValues = null, OsPlatform Platform = OsPlatform.Windows, string? ConnectAddress = null, bool NameNotInDns = false,
        DateTime? IpSeenUtc = null, ScanFailure? LastScanFailure = null, string? LastScanFailureAddress = null, string? LastScanFailureName = null,
        bool? ScanProblem = null, DateTime? LastScanAttemptUtc = null);

    public sealed record WakeDto(bool Sent, IReadOnlyList<string> Macs, int Packets, IReadOnlyList<string> Relays);

    /// <summary>Jedes Feld ist optional: weggelassen oder null = unverändert, leerer Text = löschen. Die Datumsfelder löscht <c>Clear</c>.</summary>
    public sealed record AssetRequest(string? Description = null, string? Owner = null, string? Location = null, string? CostCenter = null, string? InventoryNumber = null,
        DateOnly? PurchaseDate = null, DateOnly? WarrantyUntil = null, string? Tags = null, string? Notes = null, string[]? Clear = null, string? WakeMac = null,
        string? ConnectAddress = null);

    public sealed record HardwareDto(string DeviceType, string? FirmwareType, bool? SecureBoot, DateTime? BiosDateUtc, bool? TpmPresent, string? TpmVersion, bool? TpmReady,
        string? Gpu, int? MemorySlots, bool? BatteryPresent, int? BatteryHealthPercent, int? BatteryCycleCount,
        IEnumerable<MemoryModuleDto> MemoryModules, IEnumerable<PhysicalDiskDto> PhysicalDisks, IEnumerable<VolumeDto> Volumes,
        IEnumerable<MonitorDto> Monitors, IEnumerable<PrinterDto> Printers, IEnumerable<PrinterConnectionDto>? NetworkPrinters);

    public sealed record MemoryModuleDto(string Slot, string? Manufacturer, string? PartNumber, string? SerialNumber, long CapacityBytes, int? SpeedMhz, string? Type);

    public sealed record PhysicalDiskDto(string Model, string? SerialNumber, string? MediaType, string? BusType, long SizeBytes, string? Health);

    public sealed record VolumeDto(string Drive, bool? Protected, int? EncryptedPercent, string? Method);

    public sealed record MonitorDto(string? Manufacturer, string Model, string? SerialNumber, int? Year);

    public sealed record PrinterDto(string Name, string? Driver, string? Port, bool Network, bool Shared);
    /// <summary>GpoName with FormerGpo: the policy the connection came from before, it does not assign it any more.</summary>
    public sealed record PrinterConnectionDto(string Path, string? User, bool Default, PrinterOrigin Origin, string? GpoName, bool FormerGpo, bool FromEarlierScan);

    public sealed record PendingUpdateDto(string Title, string? KbIds, string? Classification, string? Severity, bool IsSecurity, bool IsDownloaded, long SizeBytes);

    public sealed record ImportRequest(string Names);

    public sealed record ProbeResponse(int Online);

    public sealed record SoftwareDto(string Name, string? Version, string? Publisher, string? InstallDate, bool Is64Bit, bool PerUser, bool CarriedOver);

    public sealed record RunRequest(StepType Type, string Script, int? TimeoutSeconds, StepRunAs RunAs = StepRunAs.System, int? CredentialId = null);

    /// <summary>Alles optional: ohne Angaben System und Application, kritisch bis Warnung, die letzten 24 Stunden, höchstens 200.</summary>
    public sealed record EventQueryRequest(string[]? Logs = null, EventLevel[]? Levels = null, DateTimeOffset? From = null, DateTimeOffset? To = null,
        int? Hours = null, string[]? Sources = null, int[]? EventIds = null, string? Text = null, int? Max = null);

    public sealed record EventLogDto(int ComputerId, string Computer, bool Success, string? Error, DateTime? FromUtc, DateTime? ToUtc, double Seconds,
        bool Truncated, IReadOnlyList<string> Warnings, IReadOnlyList<EventEntry> Events);

    public static IEndpointRouteBuilder MapComputerEndpoints(this IEndpointRouteBuilder app)
    {
        // Starter für Admin-PCs: öffnet Fernzugriffe direkt aus der Oberfläche (inventory://-Links).
        app.MapGet("/download/launcher", () =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, "launcher", "InventoryLauncher.exe");
            return File.Exists(path) ? Results.File(path, "application/octet-stream", "InventoryLauncher.exe") : Results.NotFound();
        }).WithTags("Downloads").WithSummary("Launcher for admin PCs").WithDescription("InventoryLauncher.exe: registers inventory:// links through which the UI opens Remote Assistance, RDP and RDP shadowing directly.");

        // Ohne Schlüssel und damit kein Geheimnis: zum Verteilen als vertrauenswürdiges Zertifikat (Gruppenrichtlinie, MDM).
        app.MapGet("/download/server-certificate", (Https.ServerCertificateService certificates) =>
                certificates.ExportPublic() is { } data ? Results.File(data, "application/pkix-cert", "inventory-server.cer") : Results.NotFound())
            .WithTags("Downloads").WithSummary("HTTPS certificate of the server")
            .WithDescription("The certificate the server currently uses for HTTPS, without its private key (DER), e.g. to trust a self-signed certificate on the clients by group policy or MDM.");

        // Enthält das Anmeldegeheimnis für Agenten, daher nur für Administratoren und mit Protokolleintrag.
        app.MapGet("/download/agent-setup", async (HttpContext http, AgentService agents, Inventory.Remoting.RunnerPackage runner, AuditService audit, CancellationToken ct) =>
        {
            try
            {
                var setup = await agents.BuildSetupAsync(runner.Files, runner.Hash, ct, runner.SelfContained?.Files, runner.SelfContained?.Hash);
                await audit.LogAsync(http.Actor(), "Agent setup downloaded", null, ct);
                return Results.File(setup, "application/zip", AgentService.SetupFileName);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
        }).RequireAuthorization(AccessControl.AdminPolicy).WithTags("Downloads").WithSummary("Agent setup").WithDescription("ZIP with the agent, its configuration (server address and enrollment secret) and Install-Agent.cmd, for distribution by group policy or an existing software distribution. Administrators only.");

        app.MapGet("/download/agent-macos", async (HttpContext http, AgentService agents, AuditService audit, CancellationToken ct) =>
        {
            try
            {
                var script = await agents.BuildMacInstallScriptAsync(ct);
                await audit.LogAsync(http.Actor(), "macOS agent install script downloaded", null, ct);
                return Results.File(System.Text.Encoding.UTF8.GetBytes(script), "text/x-shellscript", AgentService.MacScriptFileName);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
        }).RequireAuthorization(AccessControl.AdminPolicy).WithTags("Downloads").WithSummary("macOS agent install script").WithDescription("Shell script that downloads the macOS agent from this server and installs it as a LaunchDaemon (run as root, e.g. by Intune or Jamf); --uninstall removes it. Contains the enrollment secret. Administrators only.");

        // Für Intune und Jamf: bringt die Agenten mit, der Mac muss den Server bei der Installation nicht erreichen.
        app.MapGet("/download/agent-macos-pkg", async (HttpContext http, AgentService agents, Inventory.Remoting.RunnerPackage runner, AuditService audit, CancellationToken ct) =>
        {
            var binaries = new[] { RunnerRuntimes.MacArm64, RunnerRuntimes.MacX64 }
                .Select(runner.For).OfType<Inventory.Remoting.RunnerPackage>()
                .Select(p => new AgentService.MacAgentBinary(p.Runtime, Path.Combine(p.Directory, AgentProtocol.MacAgentFile), p.Hash))
                .ToList();
            // Die Agenten sind zusammen gut 70 MB: das Paket entsteht in einer temporären Datei, nicht im Speicher.
            var package = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            try
            {
                await agents.BuildMacPackageAsync(package, binaries, AppVersion.Current, ct);
                package.Position = 0;
                await audit.LogAsync(http.Actor(), "macOS agent package downloaded", null, ct);
                return Results.File(package, "application/octet-stream", AgentService.MacPackageFileName);
            }
            catch (InvalidOperationException ex)
            {
                await package.DisposeAsync();
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch
            {
                await package.DisposeAsync();
                throw;
            }
        }).RequireAuthorization(AccessControl.AdminPolicy).WithTags("Downloads").WithSummary("macOS agent package").WithDescription("Unsigned installer package (.pkg) with the macOS agent for Apple Silicon and Intel and its configuration, for Intune (\"macOS app (PKG)\") or Jamf. Installs without a connection to this server; the agent enrolls as soon as the Mac reaches it. Contains the enrollment secret. Administrators only.");

        var group = app.MapGroup("/api/computers").WithTags("Computers");

        group.MapGet("", async (string? search, ComputerService computers, CustomValueService custom, CancellationToken ct) =>
            {
                IEnumerable<Computer> list = await computers.ListAsync(ct);
                if (SearchTerms.Parse(search) is { } terms)
                {
                    var values = custom.Fields.Count > 0 ? await custom.AllAsync(ct) : [];
                    list = list.Where(c => ComputerSearch.Matches(c, terms, values.GetValueOrDefault(c.Id)));
                }
                return list.Select(ToDto);
            })
            .WithSummary("All computers").WithDescription("Master data, status and the most important inventory values of all computers. "
                + "search (optional) filters like the search of the computer list: name, DNS name, IP, logged-on or primary user, AD organizational unit, "
                + "description, operating system, model, serial number, asset data and plugin fields; several words must all match, * is a wildcard for the whole value.");

        group.MapGet("{id:int}", async (int id, ComputerService computers, CustomValueService custom, CancellationToken ct) =>
            await computers.GetAsync(id, ct) is { } computer
                ? Results.Ok(ToDto(computer) with { CustomValues = (await custom.GetAsync(id, ct)).ToDictionary(v => v.Key, v => v.Value) })
                : Results.NotFound())
            .WithSummary("One computer").WithDescription("customValues: values of the inventory fields that plugins add, by field key.").Produces<ComputerDto>().Produces(404);

        group.MapPost("", async (ImportRequest request, ComputerService computers, CancellationToken ct) =>
            (await computers.ImportAsync(request.Names, ct)).Select(ToDto))
            .RequirePermission(Permissions.ComputersEdit).WithSummary("Create computers").WithDescription("Names separated by newline, comma, semicolon or space. Returns only the newly created computers; existing ones stay unchanged.");

        group.MapPatch("{id:int}", async (int id, AssetRequest request, ComputerService computers, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            if (await computers.GetAsync(id, ct) is not { } computer)
                return Results.NotFound();
            bool Cleared(string field) => request.Clear?.Contains(field, StringComparer.OrdinalIgnoreCase) == true;
            try
            {
                // Erst prüfen, dann speichern: Eine abgelehnte Angabe lässt alles unverändert.
                computers.NormalizeConnectAddress(request.ConnectAddress);
                if (request.WakeMac is not null)
                    await computers.SetWakeMacAsync(id, request.WakeMac, ct);
                if (request.ConnectAddress is not null)
                    await computers.SetConnectAddressAsync(id, request.ConnectAddress, ct);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: 400);
            }
            var asset = computer.Asset;
            await computers.UpdateAssetAsync(id, new AssetData(request.Owner ?? asset.Owner, request.Location ?? asset.Location, request.CostCenter ?? asset.CostCenter,
                request.InventoryNumber ?? asset.InventoryNumber,
                Cleared("purchaseDate") ? null : request.PurchaseDate ?? asset.PurchaseDate, Cleared("warrantyUntil") ? null : request.WarrantyUntil ?? asset.WarrantyUntil,
                request.Tags ?? asset.Tags, request.Notes ?? asset.Notes), ct);
            if (request.Description is not null)
                await computers.UpdateAsync(id, request.Description, computer.Transport, computer.CredentialId, ct);
            await audit.LogAsync(http.Actor(), "Computer changed via API", computer.Name, ct);
            return Results.Ok(ToDto((await computers.GetAsync(id, ct))!));
        }).RequirePermission(Permissions.ComputersEdit).WithSummary("Change asset data").WithDescription("Sets description, owner, location, cost center, inventory number, purchase date, end of warranty, tags (comma-separated) and notes. Omitted fields stay unchanged; an empty string clears a text field; clear = [\"purchaseDate\", \"warrantyUntil\"] clears the dates. wakeMac: MAC address for Wake-on-LAN (empty = the adapters of the last scan). connectAddress: IP address or DNS name the server uses instead of the name, e.g. for computers the domain's DNS does not know (empty = by name).").Produces<ComputerDto>().Produces(400).Produces(404);

        group.MapPost("assets/import", async (HttpContext http, ComputerService computers, AuditService audit, CancellationToken ct) =>
        {
            using var reader = new StreamReader(http.Request.Body);
            try
            {
                var result = await computers.ImportAssetsAsync(await reader.ReadToEndAsync(ct), ct);
                if (result.Updated.Count > 0)
                    await audit.LogAsync(http.Actor(), "Asset data imported via API", string.Join(", ", result.Updated), ct);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: 400);
            }
        }).RequirePermission(Permissions.ComputersEdit).WithSummary("Import asset data").WithDescription("Body: CSV text (semicolon, comma or tab; first row = column names as in the computer CSV export or in English: Name, Owner, Location, Cost center, Inventory number, Purchase date, Warranty until, Tags, Notes, Description). An empty cell leaves the value unchanged, \"-\" clears it.").Accepts<string>("text/csv").Produces<AssetImportResult>().Produces(400);

        group.MapDelete("{id:int}", async (int id, ComputerService computers, HttpContext http, CancellationToken ct) =>
            await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) ?? (await computers.DeleteAsync([id], ct) > 0 ? Results.NoContent() : Results.NotFound()))
            .RequirePermission(Permissions.ComputersEdit).WithSummary("Delete computer").WithDescription("Deletes the computer including its inventory data and history.").Produces(204).Produces(404);

        group.MapPost("probe", async (int[]? ids, ComputerService computers, Inventory.Server.Services.ComputerScope scope, HttpContext http, CancellationToken ct) =>
        {
            // Ohne Angabe alle Rechner, mit Operator-Bereich nur die darin; eine Angabe muss ganz im Bereich liegen.
            if (ids is not { Length: > 0 })
                return Results.Ok(new ProbeResponse(await computers.ProbeAsync(await scope.AllowedAsync(http.User, ct), ct)));
            return await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, ids) ?? Results.Ok(new ProbeResponse(await computers.ProbeAsync(ids, ct)));
        })
            .RequirePermission(Permissions.ComputersScan).WithSummary("Check reachability").WithDescription("Body: JSON array of computer IDs; empty or null = all computers. Returns the number of reachable computers.");

        group.MapPost("{id:int}/wake", async (int id, WakeService wake, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            if (await wake.WakeAsync(id, ct) is not { } result)
                return Results.NotFound();
            if (result.Sent)
                await audit.LogAsync(http.Actor(), "Wake-up sent via API", result.ComputerName, ct);
            return Results.Ok(new WakeDto(result.Sent, result.Macs, result.Packets, result.Relays));
        }).RequirePermission(Permissions.ComputersScan).WithSummary("Wake computer").WithDescription("Sends Wake-on-LAN magic packets (UDP port 9), from the server and through agents in the target's subnet, to the MAC addresses of the last scan, or to the one entered for the computer. sent = false with empty macs: no MAC address known; relays: computers with an agent in the target's subnet that were asked to send the packet there. sent = false with macs: the server could not send a packet and no agent was available. Sent does not mean awake: check reachability about two minutes later.").Produces<WakeDto>().Produces(404);

        group.MapPost("{id:int}/scan", async (int id, ScanService scans, HttpContext http, CancellationToken ct) =>
            await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) ?? Results.Ok(await scans.ScanAsync(id, ct)))
            .RequirePermission(Permissions.ComputersScan).WithSummary("Inventory scan").WithDescription("Scans the computer immediately and waits for the result (seconds to minutes depending on the transport).");

        group.MapGet("{id:int}/software", async (int id, ComputerService computers, CancellationToken ct) =>
            await computers.GetDetailAsync(id, ct) is { } computer
                ? Results.Ok(computer.Software.OrderBy(s => s.Name).Select(s => new SoftwareDto(s.Name, s.Version, s.Publisher, InventoryDates.Iso(s.InstallDate), s.Is64Bit, s.PerUser, s.CarriedOver)))
                : Results.NotFound())
            .WithSummary("Installed software").WithDescription("perUser = installed in one user's profile only. carriedOver = kept from an earlier scan because that user was not logged on during the last scan.").Produces<IEnumerable<SoftwareDto>>().Produces(404);

        group.MapGet("{id:int}/updates", async (int id, ComputerService computers, CancellationToken ct) =>
            await computers.GetDetailAsync(id, ct) is { } c
                ? Results.Ok(c.PendingUpdates.OrderBy(u => u.Title).Select(u => new PendingUpdateDto(u.Title, u.KbIds, u.Classification, u.Severity, u.IsSecurity, u.IsDownloaded, u.SizeBytes)))
                : Results.NotFound())
            .WithSummary("Pending updates").WithDescription("Updates not yet installed, as of the computer's last own update search; the scan does not trigger a search.").Produces<IEnumerable<PendingUpdateDto>>().Produces(404);

        group.MapGet("{id:int}/hardware", async (int id, ComputerService computers, CancellationToken ct) =>
            await computers.GetDetailAsync(id, ct) is { } c
                ? Results.Ok(new HardwareDto(Chassis.Kind(c.ChassisType, c.Model).ToString(), c.FirmwareType, c.SecureBoot, c.BiosDateUtc, c.TpmPresent, c.TpmVersion, c.TpmReady,
                    c.Gpu, c.MemorySlots, c.BatteryPresent, c.BatteryHealthPercent, c.BatteryCycleCount,
                    c.MemoryModules.Select(m => new MemoryModuleDto(m.Slot, m.Manufacturer, m.PartNumber, m.SerialNumber, m.CapacityBytes, m.SpeedMhz, m.Type)),
                    c.PhysicalDisks.Select(d => new PhysicalDiskDto(d.Model, d.SerialNumber, d.MediaType, d.BusType, d.SizeBytes, d.Health)),
                    c.Volumes.Select(v => new VolumeDto(v.Drive, v.Protected, v.EncryptedPercent, v.Method)),
                    c.Monitors.Select(m => new MonitorDto(m.Manufacturer, m.Model, m.SerialNumber, m.Year)),
                    c.Printers.Select(p => new PrinterDto(p.Name, p.Driver, p.Port, p.Network, p.Shared)),
                    // null = noch nicht erfasst (älterer Runner, Mac).
                    c.PrinterConnectionsScanUtc is null ? null : c.PrinterConnections.Select(p => new PrinterConnectionDto(p.Path, p.UserName ?? p.UserSid, p.Default, p.Origin, p.GpoName, p.FormerGpo, p.CarriedOver))))
                : Results.NotFound())
            .WithSummary("Hardware details").WithDescription("Chassis, firmware, Secure Boot, TPM, BitLocker per volume, memory modules, physical disks, monitors and printers from the last scan. deviceType: Unknown, Desktop, Laptop, Tablet, Server or VirtualMachine. Values are null when they could not be determined.").Produces<HardwareDto>().Produces(404);

        // Lädt eine .rdp-Datei; Windows öffnet sie direkt mit der Remotedesktopverbindung.
        group.MapGet("{id:int}/rdp", async (int id, ComputerService computers, AuditService audit, HttpContext http, IStringLocalizer<SharedResource> L, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            if (await computers.GetAsync(id, ct) is not { } computer)
                return Results.NotFound();
            await audit.LogAsync(http.Actor(), L["Remote access: Remote Desktop"], computer.Name, ct);
            return Results.File(System.Text.Encoding.ASCII.GetBytes(RemoteAccessLinks.RdpFile(computer.Address)), "application/x-rdp", $"{computer.Name}.rdp");
        }).RequirePermission(Permissions.RemoteAccess).WithSummary("RDP file").WithDescription("Connection file for Remote Desktop Connection; the download is logged.").Produces(404);

        group.MapPost("{id:int}/run", async (int id, RunRequest request, RemoteJobService jobs, CredentialService credentials, AuditService audit, HttpContext http,
            IStringLocalizer<SharedResource> L, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            if (request.Type is not (StepType.Command or StepType.PowerShell))
                return Results.Problem(L["Only Command and PowerShell can be run directly."], statusCode: StatusCodes.Status400BadRequest);
            if ((request.CredentialId is not null || request.RunAs == StepRunAs.CredentialsUser) && !await http.MayUseAsync())
                return Results.Problem(StoredCredentials.Refused, statusCode: StatusCodes.Status403Forbidden);
            var credential = request.CredentialId is { } credentialId ? (await credentials.ListAsync(ct)).FirstOrDefault(c => c.Id == credentialId) : null;
            if (request.CredentialId is not null && credential is null)
                return Results.Problem(L["The chosen credentials no longer exist."], statusCode: StatusCodes.Status400BadRequest);
            await audit.LogAsync(http.Actor(), credential is null
                ? L["Remote command via API ({0})", request.Type]
                : L["Remote command via API ({0}, credentials {1})", request.Type, credential.Name], $"{L["Computer"]} {id}: {request.Script}", ct);
            var job = new JobManifest
            {
                Steps = [new JobStep { Name = L["Command"], Type = request.Type, Script = request.Script, TimeoutSeconds = request.TimeoutSeconds ?? 600, RunAs = request.RunAs }],
            };
            return Results.Ok(await jobs.RunAsync(id, job, null, ct, credentialId: request.CredentialId));
        }).RequirePermission(Permissions.RemoteCommand).WithSummary("Run command").WithDescription("Runs a command (Type = Command) or PowerShell script (Type = PowerShell) on the computer and waits for the result. RunAs: System (default, Local System), CredentialsUser (the account of the credentials, with its profile and network access) or LoggedOnUser. CredentialId: credentials to reach the computer with (see /api/credentials), instead of the ones set on the computer or the default. Logged.");

        group.MapPost("{id:int}/events", async (int id, EventQueryRequest request, EventLogService events, ComputerService computers, AuditService audit,
            IAuthorizationService authorization, HttpContext http, IStringLocalizer<SharedResource> L, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            if (await computers.GetAsync(id, ct) is not { } computer)
                return Results.NotFound();
            var query = EventLogService.Build(request.Logs, request.Levels, request.From?.UtcDateTime, request.To?.UtcDateTime, request.Hours,
                request.Sources, request.EventIds, request.Text, request.Max, DateTime.UtcNow);
            if (events.Validate(query) is { } invalid)
                return Results.Problem(invalid, statusCode: StatusCodes.Status400BadRequest);
            if (EventLogService.ReadsSecurityLog(query) && !await http.AllowsAsync(Permissions.EventsSecurity))
                return Results.Problem(L["Your role may not read the Security log (by default only administrators)."], statusCode: StatusCodes.Status403Forbidden);
            await audit.LogAsync(http.Actor(), L["Event logs queried via API"], $"{computer.Name}: {EventLogService.Describe(query)}", ct);
            return Results.Ok(ToDto(computer.Name, await events.QueryAsync(id, query, ct)));
        }).RequirePermission(Permissions.EventsRead).WithSummary("Query event logs")
            .WithDescription("Reads the event logs on the computer now and waits for the result (seconds; the runner reads them there, nothing is stored). "
                + "Logs: names or channels, default System and Application; the Security log needs the function Read the Security log (by default administrators). Levels: Critical, Error, Warning, Information, Verbose; "
                + "default Critical, Error and Warning. Period: From and To, or the last Hours (default 24). Sources: exact provider names, e.g. MsiInstaller. "
                + "Text: must occur in the message or source. Max: newest first, default 200, at most 2000. Success = false with Error when the computer could not be reached. Logged.")
            .Produces<EventLogDto>().Produces(400).Produces(403).Produces(404);

        return app;
    }

    internal static EventLogDto ToDto(string computer, EventLogOutcome outcome) =>
        new(outcome.ComputerId, computer, outcome.Success, outcome.Error, outcome.FromUtc, outcome.ToUtc, outcome.Seconds,
            outcome.Data?.Truncated ?? false, outcome.Data?.Warnings ?? [], outcome.Data?.Entries ?? []);

    internal static ComputerDto ToDto(Computer c) =>
        new(c.Id, c.Name, c.Description, c.IpAddress, c.IsOnline, c.LastSeenUtc, c.LastScanUtc, c.LastScanError, c.Transport, c.CredentialId,
            c.ReportedName, c.ReverseDnsName, c.NameMismatch, c.OsName, c.OsVersion, c.Manufacturer, c.Model, c.SerialNumber, c.MemoryBytes, c.LoggedOnUser,
            c.PrimaryUser, c.Owner, c.Location, c.CostCenter, c.InventoryNumber, c.PurchaseDate, c.WarrantyUntil, c.Tags, c.Notes, c.WakeMac, c.DnsName,
            Platform: c.Platform, ConnectAddress: c.ConnectAddress, NameNotInDns: c.NameNotInDns, IpSeenUtc: c.IpSeenUtc,
            LastScanFailure: ScanFailures.Of(c), LastScanFailureAddress: c.LastScanFailureAddress, LastScanFailureName: c.LastScanFailureName,
            ScanProblem: c.LastScanError is null ? null : c.ScanProblem, LastScanAttemptUtc: c.LastScanAttemptUtc);
}
