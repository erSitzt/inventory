using Inventory.Core;
using Inventory.Server.Services;
using Inventory.Contracts;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Server.Api;

/// <summary>
/// Schreibende API für Pakete, Sammlungen, Zeitpläne und Deployments: alles, was die Oberfläche anlegt und ändert,
/// lässt sich auch per Skript oder von einem Agenten erledigen. Jede Änderung steht im Protokoll.
/// </summary>
public static class ManagementEndpoints
{
    /// <param name="RequiredPackageIds">Voraussetzungen in Ausführungsreihenfolge; null = unverändert lassen.</param>
    public sealed record PackageRequest(string Name, string? Version, string? Description, List<StepRequest>? Steps,
        StepConditions? Detection = null, bool VerifyAfterInstall = false, List<int>? RequiredPackageIds = null,
        bool? AskUser = null, int? MaxDeferrals = null, int? DeferMinutes = null);

    /// <param name="NestedPackageId">Gesetzt = dieser Schritt führt ein anderes Paket aus; <paramref name="Definition"/> braucht dann nur den Namen.</param>
    public sealed record StepRequest(JobStep Definition, int? NestedPackageId = null);

    public sealed record StepDto(int Id, int Order, int? NestedPackageId, JobStep Definition);

    public sealed record FileDto(string Path, long Size, DateTime ModifiedUtc);

    public sealed record PackageDetailDto(int Id, string Name, string? Version, string? Description, DateTime ModifiedUtc, string? CatalogId,
        List<StepDto> Steps, List<FileDto> Files, StepConditions? Detection, bool VerifyAfterInstall, string? ApprovedBy = null, DateTime? ApprovedUtc = null,
        List<int>? RequiredPackageIds = null, bool AskUser = false, int MaxDeferrals = 0, int DeferMinutes = 0);

    public sealed record CollectionRequest(string Name, string? Description, bool IsDynamic, bool MatchAll = true, List<CollectionRule>? Rules = null, MaintenanceWindow? MaintenanceWindow = null, int? ParentId = null);

    public sealed record ParentRequest(int? ParentId);

    public sealed record CollectionDto(int Id, string Name, string? Description, bool IsDynamic, bool MatchAll, List<CollectionRule> Rules, int Computers, MaintenanceWindow? MaintenanceWindow = null, int? ParentId = null);

    public sealed record CollectionDetailDto(int Id, string Name, string? Description, bool IsDynamic, bool MatchAll, List<CollectionRule> Rules, List<int> ComputerIds, MaintenanceWindow? MaintenanceWindow = null, int? ParentId = null);

    public sealed record ScheduleRequest(string Name, ScheduleAction Action, ScheduleTrigger Trigger, bool Enabled = true, int? PackageId = null, int? CollectionId = null,
        bool ScanAfter = true, bool RetryOffline = true, DateTime? StartLocal = null, int IntervalMinutes = 60, TimeSpan? TimeOfDay = null, int DaysOfWeek = 0,
        bool RespectMaintenanceWindow = true, int? MaxFailures = null, int? MaxFailurePercent = null, int? MaxParallel = null,
        int MonthDay = 1, int MonthWeek = 2, int MonthWeekday = 2, int MonthOffsetDays = 0, DateTime? EndLocal = null, bool CatchUpMissed = true, int RecheckDays = 0,
        int? ReportId = null, int? NotificationChannelId = null, ReportFormat ReportFormat = ReportFormat.Excel, bool WakeTargets = false,
        int? PilotCollectionId = null, int PilotHoldHours = 24, int PilotMaxFailurePercent = 0);

    public sealed record ScheduleDto(int Id, string Name, bool Enabled, ScheduleAction Action, int? PackageId, int? CollectionId, bool ScanAfter, bool RetryOffline,
        ScheduleTrigger Trigger, DateTime? StartLocal, int IntervalMinutes, TimeSpan TimeOfDay, int DaysOfWeek, DateTime? LastRunUtc, DateTime? NextRunUtc, string? LastResult, bool RespectMaintenanceWindow,
        int? MaxFailures, int? MaxFailurePercent, int? MaxParallel,
        int MonthDay = 1, int MonthWeek = 2, int MonthWeekday = 2, int MonthOffsetDays = 0, DateTime? EndLocal = null, bool CatchUpMissed = true, int RecheckDays = 0,
        int? ReportId = null, int? NotificationChannelId = null, ReportFormat ReportFormat = ReportFormat.Excel, bool WakeTargets = false,
        int? PilotCollectionId = null, int PilotHoldHours = 24, int PilotMaxFailurePercent = 0);

    public sealed record DeploymentSummaryDto(int Id, int? PackageId, string PackageName, string? PackageVersion, DateTime CreatedUtc, DateTime? FinishedUtc,
        int Targets, int Succeeded, int AlreadyInstalled, int Failed, int Waiting, string? StartedBy = null, int? ScheduleId = null);

    public sealed record ResultDto(string Result);

    public sealed record TokenRequest(string Name, AccessRole Role = AccessRole.Admin, int? ValidDays = null);

    public sealed record TokenDto(int Id, string Name, string Prefix, AccessRole Role, string CreatedBy, DateTime CreatedUtc, DateTime? ExpiresUtc, DateTime? LastUsedUtc);

    public sealed record TokenCreatedDto(string Token);

    /// <summary>Ein leeres oder fehlendes Passwort lässt beim Ändern das gespeicherte unverändert.</summary>
    public sealed record CredentialRequest(string Name, string Username, string? Password = null, string? Description = null);

    /// <summary>Ohne das Passwort: es verlässt den Server nicht.</summary>
    public sealed record CredentialDto(int Id, string Name, string Username, string? Description, bool IsDefault, DateTime CreatedUtc);

    public static IEndpointRouteBuilder MapManagementEndpoints(this IEndpointRouteBuilder app)
    {
        var packages = app.MapGroup("/api/packages").WithTags("Packages").AddEndpointFilter(MapErrors).WritesRequire(Permissions.PackagesEdit);

        packages.MapGet("{id:int}", async (int id, PackageService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } package ? Results.Ok(ToDetail(package, service)) : Results.NotFound())
            .WithSummary("One package").WithDescription("Header, steps in execution order and the files in the package folder.").Produces<PackageDetailDto>().Produces(404);

        packages.MapPost("", async (PackageRequest request, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new ArgumentException("name is required");
            if ((request.Steps ?? []).Any(step => step.Definition is null || string.IsNullOrWhiteSpace(step.Definition.Name)))
                throw new ArgumentException("every step needs a definition with a name");
            if ((request.Steps ?? []).Any(step => StoredCredentials.Uses(step.Definition)) && !await http.MayUseAsync())
                return Results.Problem(StoredCredentials.Refused, statusCode: StatusCodes.Status403Forbidden);
            var package = await service.SaveAsync(null, request.Name, request.Version, request.Description, ct);
            try
            {
                foreach (var step in request.Steps ?? [])
                    await service.SaveStepAsync(package.Id, null, step.Definition, step.NestedPackageId, ct);
                await service.SaveDetectionAsync(package.Id, request.Detection, request.VerifyAfterInstall, ct);
                if (request.RequiredPackageIds is { } required)
                    await service.SetDependenciesAsync(package.Id, required, ct);
                if (request.AskUser is { } askUser)
                    await service.SaveNoticeAsync(package.Id, askUser, request.MaxDeferrals ?? UserNotice.DefaultDeferrals, request.DeferMinutes ?? UserNotice.DefaultMinutes, ct);
            }
            catch
            {
                // Kein halbes Paket zurücklassen, wenn ein Schritt ungültig ist.
                await service.DeleteAsync(package.Id, CancellationToken.None);
                throw;
            }
            await audit.LogAsync(http.Actor(), "Package created via API", $"{package.Name} ({request.Steps?.Count ?? 0} steps)", ct);
            return Results.Created($"/api/packages/{package.Id}", ToDetail((await service.GetAsync(package.Id, ct))!, service));
        }).WithSummary("Create package").WithDescription("Creates a package, optionally with its steps and its prerequisites (`requiredPackageIds`: packages that run first unless their own detection already finds them installed). Step types: Command, PowerShell, Install, Uninstall (softwareName or productCode, optional arguments), FileCopy, Registry, WindowsFeature, RemoveApp (appName, optional appKeepProvisioned), Service, Sleep, Reboot, InventoryScan. Optional per step: retries and retryDelaySeconds, minFreeDiskMb, closeProcesses (process names) with closeProcessesWarnSeconds and closeProcessesMessage. Files are uploaded separately with PUT /api/packages/{id}/files/{path}. `detection` tells the runner how to recognise that the package is already installed (softwareInstalled with optional softwareMinVersion, msiProductCode, fileExists, registryKeyExists); such computers finish as AlreadyInstalled without running a step. With `verifyAfterInstall` the detection must also hold after the last step.")
            .Produces<PackageDetailDto>(201).Produces(400);

        packages.MapPut("{id:int}", async (int id, PackageRequest request, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            // Vor dem ersten Schreiben prüfen, damit eine ungültige Voraussetzung nicht den halben Auftrag speichert.
            if (request.RequiredPackageIds is not null)
                await service.CheckDependenciesAsync(id, request.RequiredPackageIds, ct);
            await service.SaveAsync(id, request.Name, request.Version, request.Description, ct);
            await service.SaveDetectionAsync(id, request.Detection, request.VerifyAfterInstall, ct);
            if (request.RequiredPackageIds is { } required)
                await service.SetDependenciesAsync(id, required, ct);
            if (request.AskUser is { } askUser)
            {
                var current = (await service.GetAsync(id, ct))!;
                await service.SaveNoticeAsync(id, askUser, request.MaxDeferrals ?? current.MaxDeferrals, request.DeferMinutes ?? current.DeferMinutes, ct);
            }
            await audit.LogAsync(http.Actor(), "Package changed via API", request.Name, ct);
            return Results.Ok(ToDetail((await service.GetAsync(id, ct))!, service));
        }).WithSummary("Change package header").WithDescription("Changes name, version, description and the detection (`detection`, `verifyAfterInstall`; omitting `detection` removes it) and the prerequisites (`requiredPackageIds` in execution order; omitting it leaves them unchanged, an empty array removes them) and the user notice (`askUser`, `maxDeferrals`, `deferMinutes`; omitting `askUser` leaves it unchanged). Steps are managed through the step endpoints; a `steps` array here is ignored.").Produces<PackageDetailDto>().Produces(404);

        packages.MapDelete("{id:int}", async (int id, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is not { } package)
                return Results.NotFound();
            await service.DeleteAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Package deleted via API", package.Name, ct);
            return Results.NoContent();
        }).WithSummary("Delete package").WithDescription("Deletes the package including its files. Past deployments stay in the history. 409 while a running deployment uses the package.").Produces(204).Produces(404).Produces(409);

        packages.MapPost("{id:int}/steps", async (int id, StepRequest request, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (StoredCredentials.Uses(request.Definition) && !await http.MayUseAsync())
                return Results.Problem(StoredCredentials.Refused, statusCode: StatusCodes.Status403Forbidden);
            await service.SaveStepAsync(id, null, request.Definition, request.NestedPackageId, ct);
            await audit.LogAsync(http.Actor(), "Package step created via API", $"Package {id}: {request.Definition.Name}", ct);
            return Results.Ok(ToDetail((await service.GetAsync(id, ct))!, service));
        }).WithSummary("Add step").WithDescription("Appends a step to the package.").Produces<PackageDetailDto>().Produces(400).Produces(404);

        packages.MapPut("{id:int}/steps/{stepId:int}", async (int id, int stepId, StepRequest request, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            // Auch das Ändern eines Schritts, der schon als Zugangsdaten-Benutzer läuft: sonst ließe sich dessen Skript austauschen.
            var existing = (await service.GetAsync(id, ct))?.Steps.FirstOrDefault(s => s.Id == stepId)?.Definition;
            if ((StoredCredentials.Uses(request.Definition) || StoredCredentials.Uses(existing)) && !await http.MayUseAsync())
                return Results.Problem(StoredCredentials.Refused, statusCode: StatusCodes.Status403Forbidden);
            await service.SaveStepAsync(id, stepId, request.Definition, request.NestedPackageId, ct);
            await audit.LogAsync(http.Actor(), "Package step changed via API", $"Package {id}: {request.Definition.Name}", ct);
            return Results.Ok(ToDetail((await service.GetAsync(id, ct))!, service));
        }).WithSummary("Change step").Produces<PackageDetailDto>().Produces(400).Produces(404);

        packages.MapDelete("{id:int}/steps/{stepId:int}", async (int id, int stepId, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteStepAsync(id, stepId, ct);
            await audit.LogAsync(http.Actor(), "Package step deleted via API", $"Package {id}: step {stepId}", ct);
            return Results.NoContent();
        }).WithSummary("Delete step").Produces(204);

        packages.MapPost("{id:int}/steps/{stepId:int}/move", async (int id, int stepId, int direction, PackageService service, CancellationToken ct) =>
        {
            await service.MoveStepAsync(id, stepId, Math.Sign(direction), ct);
            return await service.GetAsync(id, ct) is { } package ? Results.Ok(ToDetail(package, service)) : Results.NotFound();
        }).WithSummary("Move step").WithDescription("Query parameter direction: -1 = one position up, 1 = one position down.").Produces<PackageDetailDto>().Produces(404);

        packages.MapPost("{id:int}/approve", async (int id, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            // Was ein KI-Assistent angelegt hat, gibt nur ein Mensch frei: angemeldet in der Oberfläche, nicht per API.
            if (await service.GetAsync(id, ct) is { IsAiGenerated: true })
                return Results.Problem("This package was created by an AI assistant; only an administrator signed in to the web interface can approve it.", statusCode: StatusCodes.Status403Forbidden);
            await service.ApproveAsync(id, User(http), ct);
            var package = (await service.GetAsync(id, ct))!;
            await audit.LogAsync(http.Actor(), "Package approved via API", $"{package.Name} {package.Version}".Trim(), ct);
            return Results.Ok(ToDetail(package, service));
        }).RequirePermission(Permissions.PackagesApprove).WithSummary("Approve package").WithDescription("Releases the package for deployment by operators and schedules. Every later change to steps, detection or files withdraws the approval. Packages created by an AI assistant (MCP) can only be approved in the web interface (403).")
            .Produces<PackageDetailDto>().Produces(400).Produces(403).Produces(404);

        packages.MapDelete("{id:int}/approve", async (int id, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is not { } package)
                return Results.NotFound();
            await service.RevokeApprovalAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Package approval withdrawn via API", package.Name, ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.PackagesApprove).WithSummary("Withdraw approval").Produces(204).Produces(404);

        packages.MapGet("{id:int}/msi/{**path}", async (int id, string path, PackageService service, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is null || !service.Repository.List(id).Any(f => f.RelativePath.Equals(path.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase) || f.RelativePath.Equals(path, StringComparison.OrdinalIgnoreCase)))
                return Results.NotFound();
            return Inventory.Data.MsiProperties.Read(service.Repository.Resolve(id, path)) is { } product
                ? Results.Ok(product)
                : throw new ArgumentException("the file cannot be read as an MSI");
        }).WithSummary("MSI properties of a package file").WithDescription("Product name, version and product code of an MSI in the package folder – the values for the package detection.")
            .Produces<Inventory.Data.MsiProperties.Product>().Produces(400).Produces(404);

        packages.MapDelete("{id:int}/files/{**path}", async (int id, string path, PackageService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is not { } package)
                return Results.NotFound();
            await using (await service.BeginFileChangeAsync(id, ct))
                service.Repository.Delete(id, path);
            await audit.LogAsync(http.Actor(), "Package file deleted via API", $"{package.Name}: {path}", ct);
            return Results.NoContent();
        }).WithSummary("Delete file").WithDescription("409 while a running deployment uses the package; try again when it is done.")
            .Produces(204).Produces(400).Produces(404).Produces(409);

        var deployments = app.MapGroup("/api/deployments").WithTags("Deployments").AddEndpointFilter(MapErrors).WritesRequire(Permissions.DeployStart);

        deployments.MapGet("", async (DeploymentService service, int? take, CancellationToken ct) =>
            (await service.ListAsync(Math.Clamp(take ?? 50, 1, 500), ct)).Select(d => new DeploymentSummaryDto(d.Id, d.PackageId, d.PackageName, d.PackageVersion, d.CreatedUtc, d.FinishedUtc,
                d.Targets.Count, d.Targets.Count(t => t.Status == TargetStatus.Succeeded), d.Targets.Count(t => t.Status == TargetStatus.AlreadyInstalled),
                d.Targets.Count(t => t.Status is TargetStatus.Failed or TargetStatus.Cancelled),
                d.Targets.Count(t => t.Status.IsWaiting()), d.StartedBy, d.ScheduleId)))
            .WithSummary("Recent deployments").WithDescription("Newest first; startedBy is the user or API token, with scheduleId the name of the schedule; query parameter take (default 50, at most 500).");

        deployments.MapPost("{id:int}/cancel", async (int id, DeploymentService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is not { } deployment)
                return Results.NotFound();
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, deployment.Targets.Where(t => t.ComputerId is not null).Select(t => t.ComputerId!.Value)) is { } forbidden)
                return forbidden;
            await service.CancelAsync(id);
            await audit.LogAsync(http.Actor(), "Deployment cancelled via API", $"#{id} {deployment.PackageName}", ct);
            return Results.NoContent();
        }).WithSummary("Cancel deployment").WithDescription("Stops running targets and drops targets waiting for an offline computer or a restart.").Produces(204).Produces(404);

        deployments.MapPost("{id:int}/release", async (int id, DeploymentService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is not { } deployment)
                return Results.NotFound();
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, deployment.Targets.Where(t => t.ComputerId is not null).Select(t => t.ComputerId!.Value)) is { } forbidden)
                return forbidden;
            var started = await service.ReleasePilotAsync(id, force: true, ct);
            if (started == 0)
                return Results.Problem("Nothing to release: the deployment is not waiting for a pilot group, or computers of it are still running.", statusCode: 409);
            await audit.LogAsync(http.Actor(), "Deployment released after the pilot group via API", $"#{id} {deployment.PackageName}: {started}", ct);
            return Results.NoContent();
        }).WithSummary("Release the remaining computers").WithDescription("Phased rollout: starts the computers waiting for the pilot group now, regardless of the hold time and the failure rate.").Produces(204).Produces(404).Produces(409);

        var tokens = app.MapGroup("/api/tokens").WithTags("API tokens").AddEndpointFilter(MapErrors).RequireAdmin();

        tokens.MapGet("", async (ApiTokenService service, CancellationToken ct) =>
            (await service.ListAsync(ct)).Select(t => new TokenDto(t.Id, t.Name, t.Prefix, t.Role, t.CreatedBy, t.CreatedUtc, t.ExpiresUtc, t.LastUsedUtc)))
            .WithSummary("All API tokens").WithDescription("Without the secret itself; only its first characters are kept for recognition.");

        tokens.MapPost("", async (TokenRequest request, ApiTokenService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new ArgumentException("name is required");
            if (request.Role is not (AccessRole.Viewer or AccessRole.Operator or AccessRole.Admin))
                throw new ArgumentException("role must be Viewer, Operator or Admin");
            // Ein versehentlich übergebener Wert von 0 oder darunter darf kein unbegrenzt gültiges Token ergeben.
            if (request.ValidDays is <= 0)
                throw new ArgumentException("validDays must be positive; omit it for a token without expiry");
            var secret = await service.CreateAsync(request.Name, User(http), request.ValidDays is { } days ? DateTime.UtcNow.AddDays(days) : null, ct, request.Role);
            await audit.LogAsync(http.Actor(), "API token created via API", $"{request.Name.Trim()} ({request.Role})", ct);
            return Results.Ok(new TokenCreatedDto(secret));
        }).WithSummary("Create API token").WithDescription("role: Viewer (read only), Operator (also scan, deploy, cancel, remote access) or Admin. validDays: omit for an unlimited token. The secret is returned once and cannot be retrieved later.")
            .Produces<TokenCreatedDto>().Produces(400);

        tokens.MapDelete("{id:int}", async (int id, ApiTokenService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            await audit.LogAsync(http.Actor(), "API token deleted via API", $"Token {id}", ct);
            return Results.NoContent();
        }).WithSummary("Delete API token").Produces(204);

        var credentials = app.MapGroup("/api/credentials").WithTags("Credentials").AddEndpointFilter(MapErrors).RequireAdmin();
        static CredentialDto Credential(Credential c) => new(c.Id, c.Name, c.Username, c.Description, c.IsDefault, c.CreatedUtc);
        static void Check(CredentialRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Username))
                throw new ArgumentException("name and username are required");
        }

        credentials.MapGet("", async (CredentialService service, CancellationToken ct) => (await service.ListAsync(ct)).Select(Credential))
            .WithSummary("All credentials").WithDescription("Accounts the server uses to reach computers. Passwords are never returned.");

        credentials.MapGet("{id:int}", async (int id, CredentialService service, CancellationToken ct) =>
            (await service.ListAsync(ct)).FirstOrDefault(c => c.Id == id) is { } found ? Results.Ok(Credential(found)) : Results.NotFound())
            .WithSummary("One set of credentials").Produces<CredentialDto>().Produces(404);

        credentials.MapPost("", async (CredentialRequest request, CredentialService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            Check(request);
            var created = await service.SaveAsync(null, request.Name, request.Username, request.Password, request.Description, ct);
            await audit.LogAsync(http.Actor(), "Credentials created via API", $"{created.Name} ({created.Username})", ct);
            return Results.Created($"/api/credentials/{created.Id}", Credential(created));
        }).WithSummary("Create credentials").WithDescription("The password is stored encrypted. The first credentials become the default.").Produces<CredentialDto>(201).Produces(400).Produces(409);

        credentials.MapPut("{id:int}", async (int id, CredentialRequest request, CredentialService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            Check(request);
            // Weggelassen = unverändert, leerer Text = löschen: wer nur das Passwort wechselt, soll die Beschreibung nicht verlieren.
            var description = request.Description ?? (await service.ListAsync(ct)).FirstOrDefault(c => c.Id == id)?.Description;
            var saved = await service.SaveAsync(id, request.Name, request.Username, request.Password, description, ct);
            await audit.LogAsync(http.Actor(), "Credentials changed via API", $"{saved.Name} ({saved.Username}){(string.IsNullOrEmpty(request.Password) ? "" : ", new password")}", ct);
            return Results.Ok(Credential(saved));
        }).WithSummary("Change credentials").WithDescription("An empty or omitted password keeps the stored one; an omitted description stays as well, an empty one clears it. To rotate the password, send the unchanged name and username with the new password.").Produces<CredentialDto>().Produces(400).Produces(404).Produces(409);

        credentials.MapPost("{id:int}/default", async (int id, CredentialService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if ((await service.ListAsync(ct)).FirstOrDefault(c => c.Id == id) is not { } credential)
                return Results.NotFound();
            await service.SetDefaultAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Default credentials changed via API", credential.Name, ct);
            return Results.NoContent();
        }).WithSummary("Make default").WithDescription("Computers without credentials of their own use the default.").Produces(204).Produces(404);

        credentials.MapDelete("{id:int}", async (int id, CredentialService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if ((await service.ListAsync(ct)).FirstOrDefault(c => c.Id == id) is not { } credential)
                return Results.NotFound();
            await service.DeleteAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Credentials deleted via API", $"{credential.Name} ({credential.Username})", ct);
            return Results.NoContent();
        }).WithSummary("Delete credentials").WithDescription("Computers that used them fall back to the default; a directory synchronization that used them signs in with the account of the server service again. The default credentials can only be deleted when they are the last ones – make others the default first.").Produces(204).Produces(400).Produces(404);

        var maintenanceDefault = app.MapGroup("/api/settings/maintenance-window").WithTags("Settings").AddEndpointFilter(MapErrors).WritesRequireAdmin();

        maintenanceDefault.MapGet("", async (MaintenanceService service, CancellationToken ct) => Results.Json(await service.GetDefaultAsync(ct)))
            .WithSummary("Default maintenance window").WithDescription("Applies to computers that are in no collection with a window of its own; null = no restriction.").Produces<MaintenanceWindow>();

        maintenanceDefault.MapPut("", async (MaintenanceWindow? window, MaintenanceService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            await service.SetDefaultAsync(window, ct);
            await audit.LogAsync(http.Actor(), "Default maintenance window changed via API", "", ct);
            return Results.Json(await service.GetDefaultAsync(ct));
        }).WithSummary("Set default maintenance window").WithDescription("Body: a window ({daysOfWeek, from, to}) or null to remove it.").Produces<MaintenanceWindow>();

        var collections = app.MapGroup("/api/collections").WithTags("Collections").AddEndpointFilter(MapErrors).WritesRequire(Permissions.CollectionsEdit);

        collections.MapGet("", async (CollectionService service, CancellationToken ct) =>
            (await service.ListAsync(ct)).Select(s => new CollectionDto(s.Collection.Id, s.Collection.Name, s.Collection.Description, s.Collection.IsDynamic, s.Collection.MatchAll, s.Collection.Rules, s.Count, s.Collection.MaintenanceWindow, s.Collection.ParentId)))
            .WithSummary("All collections");

        collections.MapGet("{id:int}", async (int id, CollectionService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } c
                ? Results.Ok(new CollectionDetailDto(c.Id, c.Name, c.Description, c.IsDynamic, c.MatchAll, c.Rules, [.. (await service.GetMemberIdsAsync(id, ct)).Order()], c.MaintenanceWindow, c.ParentId))
                : Results.NotFound())
            .WithSummary("One collection").WithDescription("Includes the IDs of the computers that currently belong to it (rules evaluated now for dynamic collections).").Produces<CollectionDetailDto>().Produces(404);

        collections.MapPost("", async (CollectionRequest request, CollectionService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new ArgumentException("name is required");
            var c = await service.SaveAsync(null, request.Name, request.Description, request.IsDynamic, request.MatchAll, request.Rules ?? [], new CollectionPlacement(request.MaintenanceWindow, request.ParentId), ct);
            await audit.LogAsync(http.Actor(), "Collection created via API", c.Name, ct);
            return Results.Created($"/api/collections/{c.Id}", new CollectionDto(c.Id, c.Name, c.Description, c.IsDynamic, c.MatchAll, c.Rules, 0, MaintenanceService.Normalize(request.MaintenanceWindow), request.ParentId));
        }).WithSummary("Create collection").WithDescription("Static (members assigned explicitly) or dynamic (rules). matchAll: true = all rules must apply, false = at least one. maintenanceWindow (optional): daysOfWeek as bit mask (bit 0 = Sunday … bit 6 = Saturday), from and to as local server time (\"19:00:00\"); to before from = past midnight. parentId (optional): parent in the tree view, membership is not affected.").Produces<CollectionDto>(201).Produces(400);

        collections.MapPut("{id:int}", async (int id, CollectionRequest request, CollectionService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new ArgumentException("name is required");
            // Ohne parentId bleibt die Sammlung, wo sie ist; Verschieben auf die oberste Ebene geht über PUT …/parent.
            var c = await service.SaveAsync(id, request.Name, request.Description, request.IsDynamic, request.MatchAll, request.Rules ?? [], new CollectionPlacement(request.MaintenanceWindow, request.ParentId, request.ParentId is null), ct);
            await audit.LogAsync(http.Actor(), "Collection changed via API", c.Name, ct);
            return Results.Ok(new CollectionDto(c.Id, c.Name, c.Description, c.IsDynamic, c.MatchAll, c.Rules, (await service.GetMemberIdsAsync(id, ct)).Count, MaintenanceService.Normalize(request.MaintenanceWindow), request.ParentId ?? c.ParentId));
        }).WithSummary("Change collection").WithDescription("Name, description, matchAll, rules, maintenanceWindow (omitting it removes the window) and parentId (omitting it keeps the current parent; to move to the top level use PUT /api/collections/{id}/parent); whether a collection is dynamic cannot be changed afterwards.").Produces<CollectionDto>().Produces(400).Produces(404);

        collections.MapPut("{id:int}/parent", async (int id, ParentRequest request, CollectionService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var c = await service.GetAsync(id, ct) ?? throw new KeyNotFoundException($"Collection {id} not found");
            await service.SetParentAsync(id, request.ParentId, ct);
            await audit.LogAsync(http.Actor(), "Collection moved via API", c.Name, ct);
            return Results.NoContent();
        }).WithSummary("Move collection in the tree").WithDescription("parentId: the new parent, null = top level. Only for the tree view; membership is not affected.").Produces(204).Produces(400).Produces(404);

        collections.MapDelete("{id:int}", async (int id, CollectionService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await service.GetAsync(id, ct) is not { } c)
                return Results.NotFound();
            await service.DeleteAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Collection deleted via API", c.Name, ct);
            return Results.NoContent();
        }).WithSummary("Delete collection").WithDescription("The computers themselves are kept; child collections move up one level.").Produces(204).Produces(404);

        collections.MapPost("{id:int}/members", async (int id, int[] computerIds, CollectionService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, computerIds) is { } forbidden)
                return forbidden;
            var added = await service.AddMembersAsync(id, computerIds, ct);
            await audit.LogAsync(http.Actor(), "Collection members added via API", $"Collection {id}: {added} computers", ct);
            return Results.Ok(new ResultDto($"{added} added"));
        }).WithSummary("Add members").WithDescription("Body: JSON array of computer IDs. Static collections only.");

        collections.MapDelete("{id:int}/members", async (int id, [Microsoft.AspNetCore.Mvc.FromBody] int[] computerIds, CollectionService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await Inventory.Server.Services.ComputerScope.ForbiddenAsync(http, computerIds) is { } forbidden)
                return forbidden;
            var removed = await service.RemoveMembersAsync(id, computerIds, ct);
            await audit.LogAsync(http.Actor(), "Collection members removed via API", $"Collection {id}: {removed} computers", ct);
            return Results.Ok(new ResultDto($"{removed} removed"));
        }).WithSummary("Remove members").WithDescription("Body: JSON array of computer IDs.");

        var schedules = app.MapGroup("/api/schedules").WithTags("Schedules").AddEndpointFilter(MapErrors).WritesRequire(Permissions.CollectionsEdit);

        schedules.MapGet("", async (ScheduleService service, CancellationToken ct) => (await service.ListAsync(ct)).Select(ToDto))
            .WithSummary("All schedules");

        schedules.MapPost("", async (ScheduleRequest request, ScheduleService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var schedule = Apply(new Schedule { Name = request.Name }, request);
            await service.SaveAsync(schedule, ct);
            await audit.LogAsync(http.Actor(), "Schedule created via API", schedule.Name, ct);
            return Results.Created($"/api/schedules/{schedule.Id}", ToDto(schedule));
        }).WithSummary("Create schedule").WithDescription("action: Scan or Deploy (needs packageId). trigger: Once (startLocal), Interval (intervalMinutes), Daily (timeOfDay) or Weekly (timeOfDay + daysOfWeek bitmask, bit n = day n with Sunday = 0). collectionId null = all computers. Times are server local time.")
            .Produces<ScheduleDto>(201).Produces(400);

        schedules.MapPut("{id:int}", async (int id, ScheduleRequest request, ScheduleService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if ((await service.ListAsync(ct)).FirstOrDefault(s => s.Id == id) is not { } existing)
                return Results.NotFound();
            await service.SaveAsync(Apply(existing, request), ct);
            await audit.LogAsync(http.Actor(), "Schedule changed via API", existing.Name, ct);
            return Results.Ok(ToDto(existing));
        }).WithSummary("Change schedule").Produces<ScheduleDto>().Produces(404);

        schedules.MapDelete("{id:int}", async (int id, ScheduleService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Schedule deleted via API", $"Schedule {id}", ct);
            return Results.NoContent();
        }).WithSummary("Delete schedule").Produces(204);

        schedules.MapPost("{id:int}/run", async (int id, ScheduleService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            await audit.LogAsync(http.Actor(), "Schedule started via API", $"Schedule {id}", ct);
            return Results.Ok(new ResultDto(await service.RunNowAsync(id, ct)));
        }).WithSummary("Run schedule now").WithDescription("Runs the schedule immediately without changing its regular rhythm.");

        return app;
    }

    private static string User(HttpContext http) => http.User.Identity?.Name ?? "(API, not signed in)";

    private static PackageDetailDto ToDetail(Package p, PackageService service) => new(p.Id, p.Name, p.Version, p.Description, p.ModifiedUtc, p.CatalogId,
        [.. p.Steps.OrderBy(s => s.Order).Select(s => new StepDto(s.Id, s.Order, s.NestedPackageId, s.Definition))],
        [.. service.Repository.List(p.Id).Select(f => new FileDto(f.RelativePath, f.Size, f.ModifiedUtc))], p.Detection, p.VerifyAfterInstall, p.ApprovedBy, p.ApprovedUtc,
        [.. p.Dependencies.OrderBy(d => d.Order).Select(d => d.RequiredPackageId)], p.AskUser, p.MaxDeferrals, p.DeferMinutes);

    private static ScheduleDto ToDto(Schedule s) => new(s.Id, s.Name, s.Enabled, s.Action, s.PackageId, s.CollectionId, s.ScanAfter, s.RetryOffline, s.Trigger,
        s.StartLocal, s.IntervalMinutes, s.TimeOfDay, s.DaysOfWeek, s.LastRunUtc, s.NextRunUtc, s.LastResult, s.RespectMaintenanceWindow, s.MaxFailures, s.MaxFailurePercent, s.MaxParallel,
        s.MonthDay, s.MonthWeek, s.MonthWeekday, s.MonthOffsetDays, s.EndLocal, s.CatchUpMissed, s.RecheckDays, s.ReportId, s.NotificationChannelId, s.ReportFormat, s.WakeTargets, s.PilotCollectionId, s.PilotHoldHours, s.PilotMaxFailurePercent);

    private static Schedule Apply(Schedule s, ScheduleRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name))
            throw new ArgumentException("name is required");
        if (r.Action == ScheduleAction.Deploy && r.PackageId is null)
            throw new ArgumentException("packageId is required for action Deploy");
        if (r.Action == ScheduleAction.Report && r.ReportId is null)
            throw new ArgumentException("reportId is required for action Report");
        if (!Enum.IsDefined(r.ReportFormat))
            throw new ArgumentException("reportFormat must be Excel, Pdf or Csv");
        if (r.Trigger == ScheduleTrigger.Weekly && r.DaysOfWeek == 0)
            throw new ArgumentException("daysOfWeek is required for trigger Weekly");
        if (r.Trigger == ScheduleTrigger.Once && r.StartLocal is null)
            throw new ArgumentException("startLocal is required for trigger Once");
        if (r.Trigger == ScheduleTrigger.OnMembership && r.Action != ScheduleAction.Deploy)
            throw new ArgumentException("trigger OnMembership requires action Deploy");
        if (r.Trigger == ScheduleTrigger.Monthly && (r.MonthDay is < 0 or > 31 || r.MonthWeek is < 1 or > 5 || r.MonthWeekday is < 0 or > 6 || r.MonthOffsetDays is < 0 or > 27))
            throw new ArgumentException("monthly: monthDay 0–31 (0 = use monthWeek 1–5 and monthWeekday 0–6), monthOffsetDays 0–27");
        (s.MonthDay, s.MonthWeek, s.MonthWeekday, s.MonthOffsetDays) = (r.MonthDay, r.MonthWeek, r.MonthWeekday, r.MonthOffsetDays);
        (s.EndLocal, s.CatchUpMissed, s.RecheckDays) = (r.EndLocal, r.CatchUpMissed, Math.Clamp(r.RecheckDays, 0, 365));
        (s.ReportId, s.NotificationChannelId, s.ReportFormat) = (r.ReportId, r.NotificationChannelId, r.ReportFormat);
        (s.Name, s.Enabled, s.Action, s.PackageId, s.CollectionId, s.ScanAfter, s.RetryOffline) = (r.Name, r.Enabled, r.Action, r.PackageId, r.CollectionId, r.ScanAfter, r.RetryOffline);
        (s.Trigger, s.StartLocal, s.IntervalMinutes, s.DaysOfWeek) = (r.Trigger, r.StartLocal, Math.Max(r.IntervalMinutes, 1), r.DaysOfWeek);
        s.TimeOfDay = r.TimeOfDay ?? s.TimeOfDay;
        s.RespectMaintenanceWindow = r.RespectMaintenanceWindow;
        s.WakeTargets = r.WakeTargets && r.Action == ScheduleAction.Deploy;
        var staged = r.Action == ScheduleAction.Deploy && r.Trigger != ScheduleTrigger.OnMembership;
        (s.PilotCollectionId, s.PilotHoldHours, s.PilotMaxFailurePercent) = (staged ? r.PilotCollectionId : null, Math.Clamp(r.PilotHoldHours, 0, DeploymentService.MaxPilotHoldHours), Math.Clamp(r.PilotMaxFailurePercent, 0, 100));
        (s.MaxFailures, s.MaxFailurePercent, s.MaxParallel) = (r.MaxFailures is > 0 ? r.MaxFailures : null, r.MaxFailurePercent is > 0 ? Math.Min(r.MaxFailurePercent.Value, 100) : null, r.MaxParallel is > 0 ? r.MaxParallel : null);
        return s;
    }

    /// <summary>Übersetzt die Ausnahmen der Dienste in passende Statuscodes statt 500.</summary>
    private static async ValueTask<object?> MapErrors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(ex.Message);
        }
        // Vorübergehend wie beim Hochladen: ein laufendes Deployment hält das Paket, später erneut versuchen.
        catch (PackageBusyException ex)
        {
            return Results.Conflict(ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return Results.BadRequest(ex.Message);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict("An entry with this name already exists, or a referenced entry does not exist.");
        }
    }
}
