using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Agent;
using Inventory.Remoting.Smb;
using Inventory.Remoting.WinRm;
using Inventory.Server;
using Inventory.Server.Api;
using Inventory.Server.Chat;
using Inventory.Server.Photos;
using Inventory.Server.Mcp;
using Inventory.Server.Plugins;
using Inventory.Server.Components;
using Inventory.Server.Https;
using Inventory.Server.Services;
using System.Globalization;
using Inventory.Core;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using Scalar.AspNetCore;

// Diagnose: prüft die Signatur einer Datei so, wie es die Selbstaktualisierung tut.
if (args is ["--verify-signature", var signedFile, ..] && OperatingSystem.IsWindows())
{
    var problem = SelfUpdate.VerifySignature(signedFile, args.Length > 2 ? args[2] : null, SelfUpdate.TrustedThumbprints(AppContext.BaseDirectory, null));
    Console.WriteLine(problem ?? "Signature valid.");
    return problem is null ? 0 : 1;
}

var builder = WebApplication.CreateBuilder(args);

// Einstellungen des Betreibers liegen außerhalb des Programmordners, damit Updates sie nie überschreiben.
// Umgebungsvariablen und Befehlszeile behalten Vorrang.
if (OperatingSystem.IsWindows())
{
    builder.Configuration
        .AddJsonFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Inventory", "appsettings.json"), optional: true, reloadOnChange: false)
        .AddEnvironmentVariables()
        .AddCommandLine(args);
}

// Unter Windows als Dienst lauffähig; unter Linux/WSL und in der Konsole ohne Wirkung.
builder.Host.UseWindowsService(options => options.ServiceName = "Inventory");

builder.Services.Configure<InventoryOptions>(builder.Configuration.GetSection(InventoryOptions.SectionName));
var options = builder.Configuration.GetSection(InventoryOptions.SectionName).Get<InventoryOptions>() ?? new InventoryOptions();
var dataDirectory = options.ResolveDataDirectory();
Directory.CreateDirectory(dataDirectory);
// Ein vorbereiteter Import ersetzt den Stand, bevor irgendetwas die Datenbank öffnet.
var importedOver = DataTransferService.ApplyPendingImport(dataDirectory, DateTime.Now);

builder.Services.AddDbContextFactory<InventoryDbContext>(db =>
    db.UseSqlite($"Data Source={Path.Combine(dataDirectory, "inventory.db")}"));

var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("Inventory")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));
if (OperatingSystem.IsWindows())
    dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);

builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
builder.Services.AddSingleton(TimeProvider.System);
if (options.ResolveSimulate())
{
    builder.Services.AddSingleton<IHostProbe, SimulatedHostProbe>();
    builder.Services.AddSingleton<IWakeSender, SimulatedWakeSender>();
    builder.Services.AddSingleton<IRemoteTransport>(new SimulatedTransport(TransportKind.SmbService));
    builder.Services.AddSingleton<IRemoteTransport>(new SimulatedTransport(TransportKind.WinRm));
    builder.Services.AddSingleton<IDirectorySource, SimulatedDirectorySource>();
    builder.Services.AddSingleton<IDeviceProbe, SimulatedDeviceProbe>();
    builder.Services.AddSingleton<IAddressProbe, SimulatedAddressProbe>();
    builder.Services.AddSingleton<IDnsZoneSource, SimulatedDnsZoneSource>();
    builder.Services.AddSingleton<IHypervisorSource, SimulatedHypervisorSource>();
    builder.Services.AddSingleton<IHypervisorSource>(new SimulatedXcpNgSource());
    builder.Services.AddSingleton<IHypervisorSource>(new SimulatedXcpNgSource(HypervisorKind.XenOrchestra));
    var framework = new SimulatedFrameworkInstaller();
    builder.Services.AddSingleton<IFrameworkInstaller>(framework);
    builder.Services.AddSingleton<IFrameworkSource>(framework);
}
else
{
    builder.Services.AddSingleton<IHostProbe, TcpHostProbe>();
    builder.Services.AddSingleton<IWakeSender, UdpWakeSender>();
    builder.Services.AddSingleton<IDirectorySource, LdapDirectorySource>();
    builder.Services.AddSingleton<IDeviceProbe, Inventory.Remoting.Devices.DeviceProbe>();
    builder.Services.AddSingleton<IAddressProbe, Inventory.Remoting.Devices.AddressProbe>();
    builder.Services.AddSingleton<IDnsZoneSource, LdapDnsZoneSource>();
    builder.Services.AddSingleton<IHypervisorSource>(new VCenterSource());
    builder.Services.AddSingleton<IHypervisorSource>(new XcpNgSource());
    builder.Services.AddSingleton<IHypervisorSource>(new XenOrchestraSource());
    if (OperatingSystem.IsWindows())
    {
        builder.Services.AddSingleton<SmbServiceTransport>();
        builder.Services.AddSingleton<IRemoteTransport>(sp => sp.GetRequiredService<SmbServiceTransport>());
        // .NET Framework 4.8 kommt ohne Runner auf den Rechner: über ADMIN$ und den Dienststeuer-Manager.
        builder.Services.AddSingleton<IFrameworkInstaller>(sp => sp.GetRequiredService<SmbServiceTransport>());
        builder.Services.AddSingleton<IRemoteTransport, WinRmTransport>();
    }
    builder.Services.AddSingleton<IFrameworkSource>(sp => new FrameworkDownload(Path.Combine(dataDirectory, "netfx"),
        new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
}
// Der Agent verbindet sich von sich aus; das funktioniert unabhängig vom Betriebssystem des Servers und auch in der Simulation.
builder.Services.AddSingleton(new RunnerPackage(Path.Combine(AppContext.BaseDirectory, "runner"), Path.Combine(AppContext.BaseDirectory, "runner-net10"),
    Path.Combine(AppContext.BaseDirectory, "agent-macos")));
builder.Services.AddSingleton<AgentHub>();
builder.Services.AddSingleton<IRemoteTransport, AgentTransport>();
builder.Services.AddSingleton<AgentService>();
builder.Services.AddSingleton<RemoteJobService>();
builder.Services.AddSingleton<FrameworkInstallService>();
builder.Services.AddSingleton<InventoryStore>();
builder.Services.AddSingleton<ScanService>();
builder.Services.AddSingleton<EventLogService>();
builder.Services.AddSingleton<LogSourceService>();
builder.Services.AddSingleton<LogFileService>();
builder.Services.AddSingleton<CollectionService>();
builder.Services.AddSingleton<MaintenanceService>();
builder.Services.AddSingleton(new PackageRepository(Path.Combine(dataDirectory, "repository")));
builder.Services.AddSingleton<PackageService>();
builder.Services.AddSingleton<WakeService>();
builder.Services.AddSingleton<DeploymentService>();
builder.Services.AddSingleton<DeploymentRequestService>();
builder.Services.AddSingleton<ScheduleService>();
builder.Services.AddSingleton<AdSyncService>();
builder.Services.AddSingleton<HypervisorSyncService>();
builder.Services.AddSingleton<VirtualizationService>();
builder.Services.AddSingleton<UpdatePolicyService>();
builder.Services.AddSingleton<LicensingService>();
builder.Services.AddSingleton<HeartbeatService>();
builder.Services.AddSingleton<ReportService>();
builder.Services.AddSingleton<SavedReportService>();
builder.Services.AddSingleton<TrendService>();
builder.Services.AddSingleton<LicenseService>();
builder.Services.AddSingleton<DeviceService>();
builder.Services.AddSingleton(sp => new PhotoService(sp.GetRequiredService<IDbContextFactory<InventoryDbContext>>(), Path.Combine(dataDirectory, "photos"),
    sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
builder.Services.AddSingleton<NetworkMapService>();
builder.Services.AddSingleton<CablingMapService>();
builder.Services.AddSingleton<SwitchLayoutService>();
builder.Services.AddSingleton<IpAddressService>();
builder.Services.AddSingleton<AuditService>();
builder.Services.AddSingleton<PermissionService>();
builder.Services.AddSingleton<SignInLog>();
builder.Services.AddSingleton(sp => new DataTransferService(sp.GetRequiredService<IDbContextFactory<InventoryDbContext>>(), sp.GetRequiredService<ISecretProtector>(), dataDirectory, TimeProvider.System));
builder.Services.AddSingleton(sp => new BackupService(sp.GetRequiredService<IDbContextFactory<InventoryDbContext>>(), Path.Combine(dataDirectory, "backups"), TimeProvider.System, Path.Combine(dataDirectory, "keys")));
builder.Services.AddScoped<Auditor>();
builder.Services.AddScoped<ComputerScope>();
builder.Services.AddScoped<Access>();
builder.Services.AddScoped<GuidedTour>();
builder.Services.AddScoped<Clipboard>();
builder.Services.AddScoped<ViewSettings>();
builder.Services.AddScoped<UpdateInstaller>();
// Die Hilfe verweist in die README desselben Repositorys, aus dem auch die Updates kommen.
builder.Services.AddSingleton(new HelpDocs(options.Update.Repository));
builder.Services.AddSingleton<IReleaseSource>(new GitHubReleaseSource(new HttpClient { Timeout = TimeSpan.FromMinutes(15) }));
var trustedSigners = SelfUpdate.TrustedThumbprints(AppContext.BaseDirectory, options.Update.TrustedThumbprints);
builder.Services.AddSingleton(new UpdateOptions
{
    Repository = options.Update.Repository,
    Enabled = options.Update.Enabled,
    CurrentVersion = AppVersion.Current,
    UpdatesDirectory = Path.Combine(dataDirectory, "updates"),
    CannotInstallReason = SelfUpdate.CannotInstallReason(),
    Launch = SelfUpdate.Launch,
    // Bringt die Version Zertifikate mit (oder ist ein Herausgeber konfiguriert), wird ohne gültige Signatur nichts eingespielt.
    VerifySignature = options.Update.AllowUnsigned || (trustedSigners.Count == 0 && string.IsNullOrWhiteSpace(options.Update.RequiredPublisher))
        ? null
        : setup => OperatingSystem.IsWindows() ? SelfUpdate.VerifySignature(setup, options.Update.RequiredPublisher, trustedSigners) : "Signature verification is only available on Windows.",
});
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddSingleton(new DefenderClient(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }));
builder.Services.AddSingleton<ICatalogSource>(new HttpCatalogSource(new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(30) }));
builder.Services.AddSingleton(sp => new CatalogService(sp.GetRequiredService<IDbContextFactory<InventoryDbContext>>(), sp.GetRequiredService<ICatalogSource>(),
    sp.GetRequiredService<PackageService>(), sp.GetRequiredService<CollectionService>(), sp.GetRequiredService<AuditService>(), TimeProvider.System, options.Catalog.Url, options.Catalog.IndexUrl, options.Catalog.VersionsUrl));
builder.Services.AddSingleton<PdqImportService>();
builder.Services.AddSingleton<PdqServerSource>();
builder.Services.AddHostedService<SchedulerWorker>();
builder.Services.AddHostedService<AlertWorker>();

var windowsAuthentication = options.ResolveWindowsAuthentication();
builder.Services.AddSingleton<ApiTokenService>();
builder.Services.AddInventoryAccess(options);
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddSingleton<ComputerService>();
builder.Services.AddSingleton<CredentialService>();
builder.Services.AddSingleton<IMailSender, MailKitSender>();
builder.Services.AddSingleton<IWebhookSender>(new HttpWebhookSender(new HttpClient { Timeout = TimeSpan.FromSeconds(20) }));
builder.Services.AddSingleton<NotificationService>();
builder.Services.AddSingleton<AlertQueue>();
builder.Services.AddSingleton<IAlertSink>(sp => sp.GetRequiredService<AlertQueue>());
builder.Services.AddSingleton<AlertService>();
builder.Services.AddSingleton<ReportMailer>();
builder.Services.AddSingleton<SettingsService>();
// HTTPS neben HTTP: eigener Port, Zertifikat aus den Einstellungen; Kestrel holt es bei jedem Verbindungsaufbau.
builder.Services.AddSingleton(sp => new ServerCertificateService(sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<ISecretProtector>(),
    sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<AuditService>(), TimeProvider.System, sp.GetRequiredService<ILogger<ServerCertificateService>>(),
    dataDirectory, sp.GetRequiredService<IAlertSink>(), sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
builder.Services.AddSingleton<HttpsEndpoint>();
builder.Services.AddSingleton(sp => new AcmeService(sp.GetRequiredService<ServerCertificateService>(), sp.GetRequiredService<SettingsService>(),
    sp.GetRequiredService<ISecretProtector>(), sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<AuditService>(), TimeProvider.System,
    sp.GetRequiredService<ILogger<AcmeService>>(), dataDirectory, options.Https.AcmeDirectory, sp.GetRequiredService<IAlertSink>(),
    sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
builder.Services.AddHostedService<CertificateWorker>();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ApplicationServices.GetRequiredService<HttpsEndpoint>().Configure(kestrel));
builder.Services.AddSingleton<ExampleData>();

// Enums in der REST-API als Namen statt Zahlen.
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// Sprache: Übersetzungen aus Inventory.Core/Resources/SharedResource.<kultur>.resx (IStringLocalizer); Browser-Sprache oder
// Cookie (Umschalter in der Kopfleiste), sonst die konfigurierte Standardsprache.
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
var languages = Languages.Available();
var defaultLanguage = languages.Any(l => l.Code.Equals(options.Language, StringComparison.OrdinalIgnoreCase)) ? options.Language!.ToLowerInvariant() : Languages.Source;
var supportedCultures = languages.Select(l => new CultureInfo(l.Code)).ToList();
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(defaultLanguage);
builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    o.SetDefaultCulture(defaultLanguage);
    o.SupportedCultures = supportedCultures;
    o.SupportedUICultures = supportedCultures;
    o.FallBackToParentCultures = true;
    o.FallBackToParentUICultures = true;
});
builder.Services.AddScoped<BrowserTime>();
// Je Sitzung: Zeiten erscheinen in der Zeitzone des jeweiligen Browsers.
builder.Services.AddScoped<Display>();
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Inventory API";
    document.Info.Version = AppVersion.Current;
    document.Info.Description = "REST interface of Inventory. Authenticate with an API token (Authorization: Bearer inv_…) created in the UI under " +
                                "\"API tokens\"; with Windows sign-in enabled, Negotiate works as well. Every call that executes something (scan, command, deployment) is logged.";
    document.Components ??= new();
    document.Components.SecuritySchemes ??= new Dictionary<string, Microsoft.OpenApi.IOpenApiSecurityScheme>();
    document.Components.SecuritySchemes["ApiToken"] = new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "inv_…",
        Description = "API token from the UI (API tokens).",
    };
    document.Security = [new Microsoft.OpenApi.OpenApiSecurityRequirement { [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("ApiToken", document)] = [] }];
    return Task.CompletedTask;
}));
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddMudServices(config => config.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomRight);

// Plugins zuletzt: sie können Dienste des Servers nutzen und bringen eigene Seiten, Aktionen, Aufträge und MCP-Werkzeuge mit.
var plugins = PluginLoader.Load(dataDirectory, builder.Services, builder.Configuration, AppVersion.Current);
builder.Services.AddSingleton(plugins);
builder.Services.AddSingleton<Inventory.Core.Abstractions.ICustomFieldCatalog>(plugins);
builder.Services.AddSingleton<CustomValueService>();
builder.Services.AddSingleton<SearchService>();
builder.Services.AddScoped<GlobalSearch>();
builder.Services.AddSingleton<Inventory.Plugins.ICustomFieldStore, CustomFieldStore>();
builder.Services.AddSingleton<PluginInstances>();
builder.Services.AddScoped<PluginActions>();
builder.Services.AddHostedService<PluginJobWorker>();
builder.Services.AddInventoryMcp(plugins.McpToolTypes);
builder.Services.AddInventoryChat();
builder.Services.AddSingleton<PhotoReadingStore>();
builder.Services.AddSingleton<PhotoReader>();
builder.Services.AddHostedService<PhotoReadingWorker>();

var app = builder.Build();

if (importedOver is not null)
    app.Logger.LogWarning("Imported data replaced the previous state; the previous database is kept in {Folder}", importedOver);
await using (var db = await app.Services.GetRequiredService<IDbContextFactory<InventoryDbContext>>().CreateDbContextAsync())
    await db.Database.MigrateAsync();
await app.Services.GetRequiredService<InventoryStore>().BackfillPendingUpdatesAsync();
// Meldet ein Mac schon eine neuere macOS-Version als die eingebaute, gilt sie für die Einschätzung der Sicherheitsupdates.
await using (var db = await app.Services.GetRequiredService<IDbContextFactory<InventoryDbContext>>().CreateDbContextAsync())
    foreach (var version in await db.Computers.Where(c => c.Platform == OsPlatform.MacOS).Select(c => c.OsVersion).ToListAsync())
        MacOsSupport.Observe(version);
await app.Services.GetRequiredService<HypervisorSyncService>().MigrateSettingsAsync();
await app.Services.GetRequiredService<ExampleData>().SeedSchedulesAsync();
// Standardquellen für Protokolldateien (IIS, SQL Server …): neue Versionen bringen neue mit, vorhandene bleiben, wie sie sind.
await app.Services.GetRequiredService<LogSourceService>().EnsureDefaultsAsync();
await app.Services.GetRequiredService<ExampleData>().SeedReportsAsync();
await app.Services.GetRequiredService<DeploymentService>().MarkInterruptedAsync();
await app.Services.GetRequiredService<UpdateService>().ReportPreviousAsync(startup: true);
await PluginLoader.StartAsync(plugins, app.Services, app.Logger, app.Lifetime.ApplicationStopping);
await app.Services.GetRequiredService<HttpsEndpoint>().PrepareAsync(app.Lifetime.ApplicationStopping);

app.Logger.LogInformation("Inventory {Version}. Data directory: {DataDirectory}, simulation: {Simulate}, sign-in: {Authentication}",
    AppVersion.Current, dataDirectory, options.ResolveSimulate(), string.Join(" + ", new[]
    {
        windowsAuthentication ? $"Windows ({string.Join(", ", options.DescribeAllowedGroups())})" : null,
        options.OidcEnabled ? $"OIDC ({options.Oidc.ResolveAuthority()})" : null,
    }.Where(m => m is not null).DefaultIfEmpty("none")));
if (!options.AuthenticationEnabled && !options.ResolveSimulate())
    app.Logger.LogWarning("Sign-in is disabled: anyone who can reach this address can run commands on the target computers with the stored credentials.");

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
// REST-API und MCP: ein Statuscode mit kurzer Meldung statt der HTML-Fehlerseite.
app.UseApiErrors();
// Seitenaufrufe über HTTP auf HTTPS umleiten (wenn eingeschaltet); Skripte, API und Agenten bleiben bei HTTP.
app.UseMiddleware<HttpsRedirectMiddleware>();
// Vor den Statusseiten: deren erneute Ausführung der Anfrage würde den mehrstufigen Negotiate-Handshake zerstören.
app.UseRequestLocalization();
if (options.AuthenticationEnabled)
    app.UseAuthentication();
if (options.ResolveWindowsAuthentication())
    app.UseMiddleware<WindowsSignInAuditMiddleware>();
app.UseInventoryMcpGate(options);
app.UseAuthorization();
// Nur für die Oberfläche: API-Aufrufer (Skripte, Agenten) brauchen den echten Statuscode. Der Agent meldet sich
// z. B. bei 401 neu an; die Fehlerseite würde daraus bei POST-Anfragen ein 400 machen.
app.UseWhen(context => !ApiErrors.IsMachineRequest(context),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

app.UseAntiforgery();

// Manifest, Service Worker und App-Icons holt der Browser ohne Anmeldedaten; sie enthalten nichts Schützenswertes.
string[] publicAssets = ["manifest.webmanifest", "sw.js", "img/icon-192.png", "img/icon-512.png"];
app.MapStaticAssets().Add(endpoint =>
{
    if (endpoint is RouteEndpointBuilder { RoutePattern.RawText: { } route } && publicAssets.Contains(route.TrimStart('/')))
        endpoint.Metadata.Add(new Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute());
});
// Jeder API-Endpunkt nennt seine Funktion (Seite „Berechtigungen“); lesende ohne eigene Angabe verlangen „Inventar lesen“.
var endpoints = app.MapGroup("").ReadsRequireInventory();
endpoints.MapComputerEndpoints();
endpoints.MapSearchEndpoints();
endpoints.MapLogEndpoints();
endpoints.MapPackageEndpoints();
endpoints.MapReportEndpoints();
endpoints.MapLicensingEndpoints();
endpoints.MapDeviceEndpoints();
endpoints.MapPhotoEndpoints();
endpoints.MapIpAddressEndpoints();
endpoints.MapManagementEndpoints();
endpoints.MapAgentEndpoints();
endpoints.MapTransferEndpoints();
endpoints.MapPluginEndpoints();
app.MapInventoryMcp();
// Dokumentation unter /api/docs, Beschreibung unter /api/openapi.json; gleiche Anmeldung wie die übrige API.
app.MapOpenApi("/api/openapi.json");
app.MapScalarApiReference("/api/docs", o => o.WithTitle("Inventory API").DisableDefaultFonts().WithOpenApiRoutePattern("/api/openapi.json").WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl));
app.MapInventoryLogin(options);
// Sprachumschalter: Cookie setzen und zurück zur Seite, von der der Klick kam.
app.MapGet("/language/{code}", (string code, HttpContext http) =>
{
    if (languages.Any(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
    {
        http.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(code.ToLowerInvariant())),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, HttpOnly = true, SameSite = SameSiteMode.Lax });
    }
    var back = http.Request.Headers.Referer.ToString();
    return Results.LocalRedirect(Uri.TryCreate(back, UriKind.Absolute, out var uri) && uri.Host == http.Request.Host.Host ? uri.PathAndQuery : "/");
}).AllowAnonymous().ExcludeFromDescription();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(plugins.Assemblies);

app.Run();
return 0;

// Für WebApplicationFactory in den Tests.
public partial class Program;
