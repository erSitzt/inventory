using Microsoft.Extensions.Localization;
using Inventory.Server.Services;
using Inventory.Core.Model;
using Inventory.Core;
using Inventory.Contracts;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Agent;
using Microsoft.AspNetCore.Http.Features;

namespace Inventory.Server.Api;

/// <summary>
/// Schnittstelle für die Agenten. Sie melden sich nicht als Windows-Benutzer an, sondern weisen sich mit ihrem
/// Schlüssel aus; die Endpunkte sind deshalb von der Benutzeranmeldung ausgenommen und prüfen selbst.
/// </summary>
public static class AgentEndpoints
{
    /// <summary>Wann eine abgelehnte Anmeldung je Rechnername zuletzt protokolliert wurde (Zugriff nur unter Sperre).</summary>
    private static readonly Dictionary<string, DateTime> RefusedEnrollments = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>true, wenn diese Ablehnung ins Protokoll soll: höchstens einmal am Tag je Rechnername, auch bei gleichzeitigen Anfragen.</summary>
    private static bool ShouldLogRefusal(string hostName, DateTime now)
    {
        lock (RefusedEnrollments)
        {
            if (RefusedEnrollments.TryGetValue(hostName, out var last) && now - last <= TimeSpan.FromDays(1))
                return false;
            RefusedEnrollments[hostName] = now;
            return true;
        }
    }

    /// <summary>So lange bleibt eine Job-Anfrage offen; kürzer als das Zeitlimit des Agenten.</summary>
    private static readonly TimeSpan PollWait = TimeSpan.FromSeconds(50);

    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder app)
    {
        MapPublicDownload(app);

        // Nicht in der API-Dokumentation: internes Protokoll zwischen Agent und Server (siehe Inventory.Contracts/AgentProtocol.cs).
        var group = app.MapGroup("/api/agent").AllowAnonymous().ExcludeFromDescription();

        group.MapPost("enroll", async (HttpContext http, AgentService agents, AuditService audit, CancellationToken ct) =>
        {
            var request = await ReadAsync<AgentEnrollRequest>(http, ct);
            var enrollment = request is null ? new AgentService.Enrollment(null) : await agents.EnrollWithReasonAsync(request, ct);
            if (enrollment.Refused is { } reason)
            {
                // Der Agent versucht es alle 30 Sekunden erneut: ins Protokoll nur einmal am Tag je Rechnername.
                if (ShouldLogRefusal(request!.HostName, DateTime.UtcNow))
                {
                    await audit.LogAsync(new AuditActor("(Agent)", null, AuditSource.Agent), "Agent enrollment refused", $"{reason} ({http.Connection.RemoteIpAddress})", ct);
                }
                return Results.Conflict();
            }
            if (enrollment.Key is not { } key)
                return Results.Unauthorized();
            await audit.LogAsync(new AuditActor("(Agent)", null, AuditSource.Agent), "Agent enrolled", $"{request!.HostName}, version {request.Version}, from {http.Connection.RemoteIpAddress}", ct);
            return Json(new AgentEnrollResponse { AgentKey = key });
        });

        group.MapPost("poll", async (HttpContext http, AgentService agents, AgentHub hub, RunnerPackage runner, CancellationToken ct) =>
        {
            var request = await ReadAsync<AgentPollRequest>(http, ct);
            var version = request is null ? null : AgentService.DescribeVersion(request.Version, request.RunnerHash);
            var computer = await agents.AuthenticateAsync(http.Request.Headers[AgentProtocol.KeyHeader], version, ct, https: http.Request.IsHttps,
                from: http.Connection.RemoteIpAddress);
            if (computer is null)
                return Results.Unauthorized();
            // Bietet der Server HTTPS an, wechselt der Agent dorthin, sobald die Adresse mit den Pins bei ihm funktioniert.
            if (agents.Https is { } offer)
            {
                http.Response.Headers[AgentProtocol.HttpsHeader] = offer.Url;
                if (offer.Pins.Count > 0)
                    http.Response.Headers[AgentProtocol.PinsHeader] = string.Join(",", offer.Pins);
            }
            // Veraltete Agenten aktualisieren sich zuerst; Jobs bleiben so lange in der Warteschlange. Jeder bleibt bei seiner
            // Laufzeit: ein Agent mit eigenständigem .NET 10 läuft auf einem Rechner ohne .NET Framework 4.8.
            // Fehlt dem Server die Variante des Agenten, bleibt der Agent bei seinen Dateien, statt die andere zu bekommen.
            // Ein Agent, der gerade einen Job abarbeitet, kann sich nicht austauschen: Er bekommt das Update, sobald er wieder alles
            // nimmt, und bis dahin keine weiteren Jobs (die Abfrage kehrt zurück, wenn sein Job endet).
            var current = runner.For(request?.Runtime);
            var lanes = Lanes(request?.Accepts);
            var outdated = current is not null && request?.RunnerHash != current.Hash;
            if (outdated && lanes is null or AgentLaneSet.Any)
                return Json(new AgentJobOffer { Update = new AgentUpdateOffer { Hash = current!.Hash, Files = current.Files.Select(f => Path.GetFileName(f)!).ToList() } });
            var job = await hub.DequeueAsync(computer.Name, PollWait, ct, outdated ? AgentLaneSet.None : lanes, request?.Running, request?.Holds);
            // Die Verbindung ist weg, ehe die Antwort hinausging: Der Job wartet wieder auf den Agenten.
            if (job is not null && ct.IsCancellationRequested && hub.Return(job))
                return Results.NoContent();
            return job is null
                ? Results.NoContent()
                : Json(new AgentJobOffer { Manifest = job.Manifest, Files = job.Files.Select(f => f.RelativePath).ToList() });
        });

        // Ohne Schlüssel, für einen Agenten, dessen HTTPS-Adresse nicht mehr geht: Über HTTP fragt er nur noch nach der aktuellen
        // Adresse und prüft sie mit den Pins, die er schon hat.
        group.MapGet("https", (AgentService agents, HttpContext http) =>
        {
            if (agents.Https is not { } offer)
                return Results.NotFound();
            http.Response.Headers[AgentProtocol.HttpsHeader] = offer.Url;
            if (offer.Pins.Count > 0)
                http.Response.Headers[AgentProtocol.PinsHeader] = string.Join(",", offer.Pins);
            return Results.NoContent();
        });

        // Prüft eine neue Adresse (HTTPS), bevor der Agent wechselt: gilt der Schlüssel, antwortet der Server ohne Inhalt.
        group.MapGet("ping", async (HttpContext http, AgentService agents, CancellationToken ct) =>
            await agents.AuthenticateAsync(http.Request.Headers[AgentProtocol.KeyHeader], null, ct) is null ? Results.Unauthorized() : Results.NoContent());

        group.MapGet("update/files/{index:int}", async (int index, string? runtime, HttpContext http, AgentService agents, RunnerPackage runner, CancellationToken ct) =>
            await agents.AuthenticateAsync(http.Request.Headers[AgentProtocol.KeyHeader], null, ct) is not null && runner.For(runtime) is { } files && index >= 0 && index < files.Files.Count
                ? Results.File(files.Files[index], "application/octet-stream", enableRangeProcessing: true)
                : Results.NotFound());

        // Für die Installation auf dem Mac: der Agent als eine Datei. Statt eines Agentenschlüssels genügt das Anmeldegeheimnis,
        // das das Installationsskript ohnehin enthält.
        group.MapGet("download/{runtime}", async (string runtime, HttpContext http, AgentService agents, RunnerPackage runner, CancellationToken ct) =>
        {
            if (!await agents.IsEnrollmentTokenAsync(http.Request.Headers[AgentProtocol.EnrollmentTokenHeader], ct))
                return Results.Unauthorized();
            if (runtime is not (RunnerRuntimes.MacArm64 or RunnerRuntimes.MacX64) || runner.For(runtime) is not { } package)
                return Results.NotFound();
            http.Response.Headers[AgentService.AgentHashHeader] = package.Hash;
            return Results.File(package.Files.Single(), "application/octet-stream", AgentProtocol.MacAgentFile);
        });

        group.MapGet("jobs/{jobId}/files/{index:int}", async (string jobId, int index, HttpContext http, AgentService agents, AgentHub hub, CancellationToken ct) =>
            await FindJobAsync(http, agents, hub, jobId, ct) is { } job && index >= 0 && index < job.Files.Count
                ? Results.File(job.Files[index].LocalPath, "application/octet-stream", enableRangeProcessing: true)
                : Results.NotFound());

        group.MapPost("jobs/{jobId}/progress", async (string jobId, HttpContext http, AgentService agents, AgentHub hub, CancellationToken ct) =>
        {
            if (await FindJobAsync(http, agents, hub, jobId, ct) is not { } job)
                return Results.NotFound();
            foreach (var e in await ReadAsync<List<ProgressEvent>>(http, ct) ?? [])
                job.Progress?.Report(e);
            // Der Agent meldet sich während des Jobs mindestens alle 15 Sekunden: so erfährt er auch in einem langen, stillen
            // Schritt rechtzeitig vom Abbruch.
            if (job.CancelRequested)
                http.Response.Headers[AgentProtocol.CancelHeader] = "1";
            return Results.NoContent();
        });

        // Eine Fortsetzung nach einem Neustart: Der Server hat den Job dort schon beendet und erfährt nur so, dass der Agent arbeitet.
        group.MapPost("jobs/{jobId}/continuing", async (string jobId, HttpContext http, AgentService agents, AgentHub hub, CancellationToken ct) =>
        {
            if (await agents.AuthenticateAsync(http.Request.Headers[AgentProtocol.KeyHeader], null, ct) is not { } computer)
                return Results.Unauthorized();
            if (await ReadAsync<AgentContinuation>(http, ct) is not { Sequence: > 0 } continuation)
                return Results.BadRequest();
            hub.Continues(computer.Name, jobId, continuation);
            return Results.NoContent();
        });

        // Benutzer und Passwort für einen Schritt als Konto der Zugangsdaten, verschlüsselt mit dem Schlüssel des Runners.
        // Nur für einen Schlüssel je Job und Konto, nur für Konten, die Schritte des Jobs brauchen, und nur für den Agenten, dem der Job gehört.
        group.MapPost("jobs/{jobId}/secret", async (string jobId, HttpContext http, AgentService agents, AgentHub hub, CancellationToken ct) =>
        {
            if (await FindJobAsync(http, agents, hub, jobId, ct) is not { } job)
                return Results.NotFound();
            if (await ReadAsync<SecretRequest>(http, ct) is not { } request)
                return Results.BadRequest();
            try
            {
                return job.AnswerSecret(request) is { } answer ? Json(answer) : Results.NotFound();
            }
            catch (ArgumentException)
            {
                return Results.BadRequest();
            }
        });

        group.MapPost("jobs/{jobId}/result", async (string jobId, HttpContext http, AgentService agents, AgentHub hub, DeploymentService deployments, CancellationToken ct) =>
        {
            if (await agents.AuthenticateAsync(http.Request.Headers[AgentProtocol.KeyHeader], null, ct) is not { } computer)
                return Results.NotFound();
            // Ein Scan-Ergebnis mit mehreren hundert Programmen und Diensten ist größer als das Standardlimit erlaubt.
            // Nicht jeder Server bietet die Grenze an (der Testserver etwa nicht).
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = 64 * 1024 * 1024;
            if (hub.Find(jobId, computer.Name) is { } job)
            {
                job.ReceivingResult(true);
                try
                {
                    if (await ReadAsync<JobResult>(http, ct) is not { } result)
                        return Results.BadRequest();
                    hub.Complete(job, result);
                    return Results.NoContent();
                }
                finally
                {
                    job.ReceivingResult(false);
                }
            }
            // Der Server kennt den Job nicht mehr, weil er inzwischen neu gestartet wurde: das Ergebnis gehört dann zu einem
            // unterbrochenen Ziel. Alles andere (unbekannt oder schon übernommen) meldet 404; der Agent verwirft es daraufhin.
            // Das Ergebnis muss selbst zu diesem Job gehören, nicht nur unter seiner Adresse eintreffen.
            if (await ReadAsync<JobResult>(http, ct) is not { } late || late.JobId != jobId)
                return Results.BadRequest();
            if (late.Sequence > 0)
                hub.ContinuationEnded(computer.Name, jobId, late.Sequence);
            if (await deployments.AdoptResultAsync(computer.Id, jobId, late, ct))
                return Results.NoContent();
            // Das Ziel speichert gerade sein vorheriges Ergebnis (Job eben beendet oder abgelaufen): später erneut versuchen lassen.
            return await deployments.IsSettlingAsync(computer.Id, jobId, ct) ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable) : Results.NotFound();
        });

        return app;
    }

    private static async Task<AgentJob?> FindJobAsync(HttpContext http, AgentService agents, AgentHub hub, string jobId, CancellationToken ct)
    {
        if (await agents.AuthenticateAsync(http.Request.Headers[AgentProtocol.KeyHeader], null, ct) is not { } computer
            || hub.Find(jobId, computer.Name) is not { } job)
            return null;
        // Jede Meldung zum Job (Dateien, Fortschritt, auch ohne neue Zeilen) zeigt: der Agent arbeitet noch daran. Das Ergebnis
        // zählt eigens, solange es ankommt (siehe AgentJob.ReceivingResult).
        job.Touch();
        return job;
    }

    // Agent und Server teilen sich das Format aus den Contracts (JobJson), nicht die JSON-Einstellungen der übrigen API.
    /// <summary><see cref="AgentPollRequest.Accepts"/>; null = ein älterer Agent, der einen Job nach dem anderen abarbeitet.</summary>
    internal static AgentLaneSet? Lanes(string? accepts) => accepts switch
    {
        null or "" => null,
        AgentLanes.Light => AgentLaneSet.Light,
        AgentLanes.Heavy => AgentLaneSet.Heavy,
        _ => AgentLaneSet.Any,
    };

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
    {
        using var reader = new StreamReader(http.Request.Body);
        var body = await reader.ReadToEndAsync(ct);
        try
        {
            return body.Length == 0 ? default : JobJson.Deserialize<T>(body);
        }
        catch (System.Text.Json.JsonException)
        {
            return default;
        }
    }

    private static IResult Json<T>(T value) => Results.Content(JobJson.Serialize(value), "application/json");

    /// <summary>
    /// Download-Seite für den Agenten ohne Anmeldung, wenn ein Administrator sie geöffnet hat: gedacht, um an einem neuen
    /// Rechner die Seite aufzurufen und den Agenten fertig eingerichtet zu installieren. Geschlossen antwortet alles mit 404.
    /// </summary>
    private static void MapPublicDownload(IEndpointRouteBuilder app)
    {
        // Nichts davon darf zwischengespeichert werden: das Paket enthält das Anmeldegeheimnis, und ob die Seite offen ist, entscheidet jede Anfrage neu.
        var group = app.MapGroup("/" + AgentService.PublicPagePath).AllowAnonymous().ExcludeFromDescription().AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapGet("", async (AgentService agents, IStringLocalizer<SharedResource> L, CancellationToken ct) =>
        {
            if (await agents.GetPublicDownloadUntilAsync(ct) is null)
                return Results.NotFound();
            var serverUrl = await agents.GetServerUrlAsync(ct);
            return string.IsNullOrWhiteSpace(serverUrl)
                ? Results.Content(Page(L, L["The server address for agents is not set yet. An administrator can enter it under Settings → Agents."], null, null), "text/html; charset=utf-8")
                : Results.Content(Page(L, null, $"irm {serverUrl}/{AgentService.PublicScriptPath} | iex", $"curl -fsSL {serverUrl}/{AgentService.PublicMacScriptPath} | sudo bash"), "text/html; charset=utf-8");
        });

        group.MapGet("setup.zip", async (HttpContext http, AgentService agents, RunnerPackage runner, AuditService audit, CancellationToken ct) =>
        {
            if (await agents.GetPublicDownloadUntilAsync(ct) is null)
                return Results.NotFound();
            try
            {
                var setup = await agents.BuildSetupAsync(runner.Files, runner.Hash, ct, runner.SelfContained?.Files, runner.SelfContained?.Hash);
                // Das Paket enthält das Anmeldegeheimnis: wer es geholt hat, soll nachvollziehbar sein.
                await audit.LogAsync(new AuditActor("(anonymous)", null, AuditSource.Agent), "Agent setup downloaded from the public page", $"from {http.Connection.RemoteIpAddress}", ct);
                return Results.File(setup, "application/zip", AgentService.SetupFileName);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
        });

        group.MapGet("macos/install.sh", async (HttpContext http, AgentService agents, AuditService audit, CancellationToken ct) =>
        {
            if (await agents.GetPublicDownloadUntilAsync(ct) is null)
                return Results.NotFound();
            try
            {
                var script = await agents.BuildMacInstallScriptAsync(ct);
                await audit.LogAsync(new AuditActor("(anonymous)", null, AuditSource.Agent), "macOS agent install script downloaded from the public page", $"from {http.Connection.RemoteIpAddress}", ct);
                return Results.Text(script, "text/plain; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
        });

        group.MapGet("install.ps1", async (HttpContext http, AgentService agents, AuditService audit, CancellationToken ct) =>
        {
            if (await agents.GetPublicDownloadUntilAsync(ct) is null)
                return Results.NotFound();
            try
            {
                var script = await agents.BuildInstallScriptAsync(ct);
                await audit.LogAsync(new AuditActor("(anonymous)", null, AuditSource.Agent), "Agent install script downloaded from the public page", $"from {http.Connection.RemoteIpAddress}", ct);
                return Results.Text(script, "text/plain; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
        });
    }

    /// <summary>Eine Seite ohne Skripte und ohne die Oberfläche der Anwendung: sie soll auf einem frischen Rechner in jedem Browser laufen.</summary>
    private static string Page(IStringLocalizer<SharedResource> L, string? problem, string? command, string? macCommand)
    {
        static string H(string text) => System.Net.WebUtility.HtmlEncode(text);
        var body = problem is not null
            ? $"<p class=\"warn\">{H(problem)}</p>"
            : $"""
               <h2>Windows</h2>
               <ol>
                 <li>{H(L["Download the agent setup."])}<br><a class="button" href="/{AgentService.PublicSetupPath}">{H(L["Download agent setup"])}</a></li>
                 <li>{H(L["Unpack the ZIP file."])}</li>
                 <li>{H(L["Right-click Install-Agent.cmd and choose \"Run as administrator\"."])}</li>
               </ol>
               <h2>{H(L["Or in one step"])}</h2>
               <p>{H(L["Open Windows PowerShell as administrator and run:"])}</p>
               <pre>{H(command!)}</pre>
               <h2>Mac</h2>
               <p>{H(L["In Terminal of an account with administrator rights, run (sudo asks for that account's password; without such an account use the install script from Settings → Agents via MDM):"])}</p>
               <pre>{H(macCommand!)}</pre>
               <p class="note">{H(L["The computer appears in Inventory under \"Computers\" a few seconds after the installation. The setup is configured for this server; nothing has to be entered."])}</p>
               """;
        return $$"""
            <!DOCTYPE html>
            <html lang="{{H(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)}}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="robots" content="noindex">
              <title>{{H(L["Install the Inventory agent"])}}</title>
              <link rel="icon" href="/favicon.ico" sizes="any">
              <style>
                body { font-family: "Segoe UI", system-ui, sans-serif; background: #f4f5fa; color: #01244f; margin: 0; }
                main { max-width: 640px; margin: 8vh auto; background: #fff; border-radius: 14px; padding: 32px 40px; box-shadow: 0 6px 24px rgba(1, 36, 79, .08); }
                h1 { font-size: 1.5rem; margin-top: 0; }
                .logo { display: block; height: 48px; width: auto; margin-bottom: 20px; }
                h2 { font-size: 1.05rem; margin-top: 2rem; }
                li { margin-bottom: 1rem; line-height: 1.5; }
                .button { display: inline-block; margin-top: .5rem; padding: .65rem 1.2rem; border-radius: 8px; background: #0664aa; color: #fff; text-decoration: none; font-weight: 600; }
                pre { background: #01244f; color: #e0f2fe; padding: 12px 16px; border-radius: 8px; overflow-x: auto; user-select: all; }
                .note { color: #555; font-size: .9rem; }
                .warn { color: #b45309; }
              </style>
            </head>
            <body>
              <main>
                <img class="logo" src="/img/logo.png" alt="Inventory">
                <h1>{{H(L["Install the Inventory agent"])}}</h1>
                {{body}}
              </main>
            </body>
            </html>
            """;
    }
}
