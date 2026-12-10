using System.Globalization;
using System.Text.Json;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Verwaltet die Alarmregeln und wertet sie aus: gemeldet wird nur, was sich seit dem letzten Durchlauf geändert hat.</summary>
public sealed class AlertService(IDbContextFactory<InventoryDbContext> dbFactory, CollectionService collections, NotificationService notifications,
    AlertQueue queue, SettingsService settings, TimeProvider time, IStringLocalizer<SharedResource>? localizer = null, LicenseService? licenses = null,
    IpAddressService? addresses = null)
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;

    /// <summary>Regeln, die den Datenbestand ablesen, laufen in diesem Abstand; gemeldete Ereignisse gehen bei jedem Durchlauf hinaus.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    /// <summary>So viele Zeilen stehen höchstens in einer Nachricht.</summary>
    private const int MaxNames = 20;

    public async Task<List<AlertRule>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.AlertRules.AsNoTracking().Include(r => r.Collection).Include(r => r.Channels).OrderBy(r => r.Name).ToListAsync(ct);
    }

    /// <summary>Legt eine Regel an (Id 0) oder ändert sie. Ändert sich, worauf sie achtet, beginnt sie mit einem neuen Ausgangsstand.</summary>
    /// <exception cref="ArgumentException">Pflichtangaben fehlen.</exception>
    public async Task<AlertRule> SaveAsync(AlertRule input, IReadOnlyCollection<int> channelIds, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new ArgumentException(L["Name is missing"]);
        if (AlertRule.NeedsCollection(input.Kind) && input.CollectionId is null)
            throw new ArgumentException(L["Please choose a collection."]);
        if (AlertRule.NeedsThreshold(input.Kind) && input.Threshold is not > 0)
            throw new ArgumentException(L["The threshold must be at least 1."]);
        var isCheck = AlertRule.IsCheck(input.Kind);
        var check = isCheck ? Normalize(input.Kind, input.Check) : null;
        if (check?.InCollection == true && input.CollectionId is null)
            throw new ArgumentException(L["Please choose a collection."]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rule = input.Id == 0 ? null : await db.AlertRules.Include(r => r.Channels).FirstOrDefaultAsync(r => r.Id == input.Id, ct) ?? throw new KeyNotFoundException(L["Rule {0} not found", input.Id]);
        if (rule is null)
        {
            rule = new AlertRule { Name = input.Name.Trim(), CreatedUtc = time.GetUtcNow().UtcDateTime };
            db.AlertRules.Add(rule);
        }
        var collectionId = AlertRule.NeedsCollection(input.Kind) || check?.InCollection == true ? input.CollectionId : null;
        var threshold = AlertRule.NeedsThreshold(input.Kind) ? input.Threshold : null;
        // Eine Prüfung einer anderen Art hat andere Probleme; die bisherigen gelten nicht mehr.
        if (input.Id != 0 && rule.Kind != input.Kind && AlertRule.IsCheck(rule.Kind))
            await db.AlertProblems.Where(p => p.RuleId == rule.Id).ExecuteDeleteAsync(ct);
        if (input.Id == 0 || rule.Kind != input.Kind || rule.CollectionId != collectionId || rule.Threshold != threshold || rule.Check != check
            || isCheck && input.Enabled && !rule.Enabled)
        {
            // Regeln, die auf Neues achten, sehen ab jetzt hin: nichts Älteres wird nachgemeldet, und nichts geht bis zum ersten Durchlauf verloren.
            // Prüfungen beginnen neu: Was nach der Änderung nicht mehr zutrifft, schließt still, statt als behoben gemeldet zu werden.
            rule.State = input.Kind is AlertKind.DeploymentFailed or AlertKind.NewComputer or AlertKind.NewDevice ? Stamp(time.GetUtcNow().UtcDateTime) : null;
            rule.LastCheckedUtc = null;
        }
        rule.Check = check;
        var digest = isCheck && input.DigestMinutes is { } minutes ? Math.Clamp(minutes, 0, 24 * 60 - 1) : (int?)null;
        // Die erste Sammelmail kommt zur nächsten Uhrzeit, nicht sofort für einen längst vergangenen Termin.
        if (digest is not null && rule.DigestMinutes is null)
            rule.LastDigestUtc = time.GetUtcNow().UtcDateTime;
        rule.DigestMinutes = digest;
        rule.SendResolved = input.SendResolved;
        rule.ReminderHours = Math.Clamp(input.ReminderHours, 0, 30 * 24);
        rule.ReportExisting = input.ReportExisting;
        rule.Name = input.Name.Trim();
        rule.Kind = input.Kind;
        rule.Enabled = input.Enabled;
        rule.CollectionId = collectionId;
        rule.Threshold = threshold;
        rule.CooldownMinutes = Math.Clamp(input.CooldownMinutes, 0, 7 * 24 * 60);
        rule.Channels.Clear();
        rule.Channels.AddRange(await db.NotificationChannels.Where(c => channelIds.Contains(c.Id)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        return rule;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.AlertRules.Where(r => r.Id == id).ExecuteDeleteAsync(ct);
    }

    /// <summary>So oft wird ein gemeldetes Ereignis erneut versucht, wenn kein Kanal es annimmt (ein Versuch je Durchlauf).</summary>
    public const int MaxEventAttempts = 20;

    /// <summary>Ein Durchlauf: gemeldete Ereignisse verteilen und fällige Regeln am Datenbestand prüfen. Liefert die Zahl zugestellter Nachrichten.</summary>
    public async Task<int> EvaluateAsync(CancellationToken ct = default)
    {
        var events = queue.Drain();
        var now = time.GetUtcNow().UtcDateTime;
        List<AlertRule> rules;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            rules = await db.AlertRules.AsNoTracking().Include(r => r.Channels).Where(r => r.Enabled).OrderBy(r => r.Id).ToListAsync(ct);
        if (rules.Count == 0)
            return 0;

        var baseUrl = await settings.GetLinkBaseAsync(ct);
        var sent = 0;
        // Ereignisse, die eine Regel verschicken wollte, und ob irgendein Kanal sie angenommen hat.
        var attempted = new HashSet<AlertEvent>();
        var accepted = new HashSet<AlertEvent>();
        foreach (var rule in rules)
        {
            var isEvent = AlertRule.IsEvent(rule.Kind);
            if (!isEvent && rule.LastCheckedUtc is { } last && now - last < PollInterval)
                continue;
            var inCooldown = rule.LastFiredUtc is { } fired && now - fired < TimeSpan.FromMinutes(rule.CooldownMinutes);
            var channelIds = rule.Channels.Count == 0 ? null : rule.Channels.Select(c => c.Id).ToList();
            var ruleLink = Link(baseUrl, "notifications?tab=rules");

            if (isEvent)
            {
                // In der Pause verfällt, was geschieht; das ist ihr Zweck.
                if (inCooldown)
                    continue;
                string? lastTitle = null;
                foreach (var alert in events.Where(e => e.Kind == rule.Kind))
                {
                    attempted.Add(alert);
                    var message = new Notification(alert.Title, alert.Text, NotificationSeverity.Error, Link(baseUrl, alert.Path)) { Rule = rule.Name, RuleLink = ruleLink };
                    if (!Delivered(await notifications.SendAsync(message, channelIds, ct)))
                        continue;
                    accepted.Add(alert);
                    lastTitle = alert.Title;
                    sent++;
                }
                if (lastTitle is not null)
                    await StoreAsync(rule.Id, rule.State, checkedUtc: null, firedUtc: now, lastTitle, ct);
                continue;
            }

            if (AlertRule.IsCheck(rule.Kind))
            {
                // Prüfungen kennen keine Pause: Sie melden jedes Problem ohnehin nur einmal.
                var (checkSent, title) = await CheckAsync(rule, now, baseUrl, ct);
                sent += checkSent;
                await StoreAsync(rule.Id, null, now, checkSent > 0 ? now : null, title, ct);
                continue;
            }

            var polled = await PollAsync(rule, now, baseUrl, ct);
            var (messages, state) = (polled.Messages, polled.State);
            if (messages.Count == 0 || inCooldown)
            {
                await StoreAsync(rule.Id, state, now, firedUtc: null, null, ct);
                continue;
            }
            var undelivered = new List<int>();
            for (var i = 0; i < messages.Count; i++)
            {
                if (!Delivered(await notifications.SendAsync(messages[i] with { Rule = rule.Name, RuleLink = ruleLink }, channelIds, ct)))
                    undelivered.Add(i);
            }
            var delivered = messages.Count - undelivered.Count;
            sent += delivered;
            // Nahm kein Kanal etwas an, bleibt der Ausgangsstand stehen: der nächste Durchlauf findet dieselbe Veränderung wieder.
            if (delivered == 0)
                await StoreAsync(rule.Id, rule.State, now, firedUtc: null, null, ct);
            else
                await StoreAsync(rule.Id, undelivered.Count > 0 && polled.StateWithout is not null ? polled.StateWithout(undelivered) : state, now, now,
                    messages[Enumerable.Range(0, messages.Count).Last(i => !undelivered.Contains(i))].Title, ct);
        }

        sent += await DigestAsync(rules, now, baseUrl, ct);

        // Was niemand annehmen konnte (Mailserver nicht erreichbar), kommt beim nächsten Durchlauf noch einmal.
        foreach (var alert in attempted.Where(a => !accepted.Contains(a) && a.Attempts + 1 < MaxEventAttempts))
            queue.Raise(alert with { Attempts = alert.Attempts + 1 });
        return sent;
    }

    private static bool Delivered(List<NotificationResult> results) => results.Any(r => r.Error is null);

    private async Task StoreAsync(int ruleId, string? state, DateTime? checkedUtc, DateTime? firedUtc, string? lastMessage, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.AlertRules.Where(r => r.Id == ruleId).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.State, state)
            .SetProperty(r => r.LastCheckedUtc, r => checkedUtc ?? r.LastCheckedUtc)
            .SetProperty(r => r.LastFiredUtc, r => firedUtc ?? r.LastFiredUtc)
            .SetProperty(r => r.LastMessage, r => firedUtc != null ? lastMessage : r.LastMessage), ct);
    }

    /// <summary>Liest den Datenbestand für eine Regel ab und liefert die Nachrichten samt neuem Ausgangsstand.</summary>
    /// <param name="StateWithout">
    /// Für Regeln, die mehrere unabhängige Dinge auf einmal melden: der Stand, wenn die Nachrichten mit diesen Nummern nicht
    /// zugestellt wurden – sie gelten dann als noch nicht gemeldet und kommen beim nächsten Durchlauf wieder.
    /// </param>
    private sealed record Polled(List<Notification> Messages, string? State, Func<IReadOnlyCollection<int>, string?>? StateWithout = null);

    private async Task<Polled> PollAsync(AlertRule rule, DateTime now, string? baseUrl, CancellationToken ct)
    {
        var messages = new List<Notification>();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        switch (rule.Kind)
        {
            case AlertKind.CollectionEntered or AlertKind.CollectionCount:
            {
                var collection = rule.CollectionId is null ? null : await db.Collections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == rule.CollectionId, ct);
                if (collection is null)
                    return new Polled(messages, rule.State);
                var members = await collections.GetMemberIdsAsync(collection.Id, ct);
                var link = Link(baseUrl, $"computers?collection={collection.Id}");
                if (rule.Kind == AlertKind.CollectionCount)
                {
                    var above = members.Count >= rule.Threshold;
                    // Gemeldet wird der Übergang von "darunter" zu "erreicht"; der erste Durchlauf legt nur den Stand fest.
                    if (above && rule.State == bool.FalseString)
                        messages.Add(new Notification(L["{0} computers in \"{1}\"", members.Count, collection.Name],
                            L["The collection \"{0}\" now has {1} members (threshold {2}).", collection.Name, members.Count, rule.Threshold!], NotificationSeverity.Warning, link));
                    return new Polled(messages, above.ToString());
                }

                // Der erste Durchlauf legt nur den Ausgangsstand fest: wer schon Mitglied ist, ist nicht "neu hinzugekommen".
                if (rule.State is not null)
                {
                    var known = JsonSerializer.Deserialize<HashSet<int>>(rule.State) ?? [];
                    var entered = members.Where(id => !known.Contains(id)).ToList();
                    if (entered.Count > 0)
                    {
                        var computers = await db.Computers.AsNoTracking().Where(c => entered.Contains(c.Id)).OrderBy(c => c.Name)
                            .Select(c => new { c.Id, c.Name, c.IpAddress }).ToListAsync(ct);
                        messages.Add(new Notification(L["{0} new in \"{1}\"", computers.Count, collection.Name],
                            L["These computers are new in the collection \"{0}\".", collection.Name], NotificationSeverity.Warning, link)
                        {
                            Table = Table(L["Computer"], L["IP address"], null, computers.Select(c => new NotificationRow(c.Name, Link(baseUrl, $"computers/{c.Id}"), c.IpAddress))),
                        });
                    }
                }
                return new Polled(messages, JsonSerializer.Serialize(members.Order()));
            }
            case AlertKind.ScanErrors:
            {
                // Nur echte Fehler: offline, im VPN oder ein veralteter DNS-Eintrag sind der Normalfall und zählen nicht.
                var count = await db.Computers.CountAsync(ScanFailures.HasProblem, ct);
                var above = count >= rule.Threshold;
                if (above && rule.State == bool.FalseString)
                {
                    var failed = await db.Computers.AsNoTracking().Where(ScanFailures.HasProblem).OrderBy(c => c.Name)
                        .Select(c => new { c.Id, c.Name, c.LastScanError }).Take(MaxNames).ToListAsync(ct);
                    messages.Add(new Notification(L["{0} computers with scan errors", count],
                        L["{0} computers failed their last scan (threshold {1}).", count, rule.Threshold!], NotificationSeverity.Warning, Link(baseUrl, "computers"))
                    {
                        Table = Table(L["Computer"], null, L["Error"],
                            failed.Select(c => new NotificationRow(c.Name, Link(baseUrl, $"computers/{c.Id}"), Value: Shorten(c.LastScanError!), Level: NotificationSeverity.Warning)), count),
                    });
                }
                return new Polled(messages, above.ToString());
            }
            case AlertKind.DeploymentFailed:
            {
                var since = Since(rule, now);
                // Ein gestufter Rollout ist erst zu Ende, wenn die übrigen Rechner gelaufen oder verworfen sind – nicht schon nach der Pilotgruppe.
                var finished = await db.Deployments.AsNoTracking().Where(d => d.FinishedUtc != null && d.FinishedUtc > since && !d.Targets.Any(t => t.Status == TargetStatus.WaitingPilot))
                    .Select(d => new { d.Id, d.PackageName, d.FinishedUtc, d.StopReason, Total = d.Targets.Count, Failed = d.Targets.Count(t => t.Status == TargetStatus.Failed) })
                    .OrderBy(d => d.FinishedUtc).ToListAsync(ct);
                foreach (var deployment in finished.Where(d => d.Failed > 0))
                {
                    var targets = await db.DeploymentTargets.AsNoTracking().Where(t => t.DeploymentId == deployment.Id && t.Status == TargetStatus.Failed)
                        .OrderBy(t => t.ComputerName).Select(t => new { t.ComputerId, t.ComputerName, t.Error }).Take(MaxNames).ToListAsync(ct);
                    messages.Add(new Notification(L["Deployment #{0} \"{1}\": {2} of {3} failed", deployment.Id, deployment.PackageName, deployment.Failed, deployment.Total],
                        L["The deployment of \"{0}\" has finished; {1} of {2} computers failed.", deployment.PackageName, deployment.Failed, deployment.Total]
                            + (deployment.StopReason is null ? "" : $" {deployment.StopReason}."),
                        NotificationSeverity.Error, Link(baseUrl, $"deployments/{deployment.Id}"))
                    {
                        Table = Table(L["Computer"], null, L["Error"], targets.Select(t => new NotificationRow(t.ComputerName,
                            t.ComputerId is { } id ? Link(baseUrl, $"computers/{id}") : null, Value: t.Error is null ? null : Shorten(t.Error), Level: NotificationSeverity.Error)),
                            deployment.Failed),
                    });
                }
                return new Polled(messages, Stamp(finished.Count == 0 ? since : finished[^1].FinishedUtc!.Value));
            }
            case AlertKind.NewComputer:
            {
                var since = Since(rule, now);
                var created = await db.Computers.AsNoTracking().Where(c => c.CreatedUtc > since).OrderBy(c => c.CreatedUtc).Select(c => new { c.Id, c.Name, c.IpAddress, c.CreatedUtc }).ToListAsync(ct);
                if (created.Count > 0)
                    messages.Add(new Notification(L["{0} new computers", created.Count], L["These computers were added to the inventory."], NotificationSeverity.Info, Link(baseUrl, "computers"))
                    {
                        Table = Table(L["Computer"], L["IP address"], null, created.Select(c => new NotificationRow(c.Name, Link(baseUrl, $"computers/{c.Id}"), c.IpAddress))),
                    });
                return new Polled(messages, Stamp(created.Count == 0 ? since : created[^1].CreatedUtc));
            }
            case AlertKind.NewDevice:
            {
                var since = Since(rule, now);
                var found = await db.NetworkDevices.AsNoTracking().Where(d => d.FirstSeenUtc > since).OrderBy(d => d.FirstSeenUtc)
                    .Select(d => new { d.Id, d.IpAddress, d.Name, d.DiscoveredName, d.FirstSeenUtc }).ToListAsync(ct);
                if (found.Count > 0)
                    messages.Add(new Notification(L["{0} new devices", found.Count], L["The device scan found these addresses for the first time."], NotificationSeverity.Info, Link(baseUrl, "devices"))
                    {
                        Table = Table(L["Device"], L["IP address"], null, found.Select(d => (d.Name ?? d.DiscoveredName) is { } name
                            ? new NotificationRow(name, Link(baseUrl, $"devices/{d.Id}"), d.IpAddress)
                            : new NotificationRow(d.IpAddress, Link(baseUrl, $"devices/{d.Id}")))),
                    });
                return new Polled(messages, Stamp(found.Count == 0 ? since : found[^1].FirstSeenUtc));
            }
            case AlertKind.LicenseExceeded:
            {
                if (licenses is null)
                    return new Polled(messages, rule.State);
                var exceeded = (await licenses.UsageAsync(ct)).Where(u => u.Exceeded).ToList();
                // Gemeldet wird eine Lizenz, wenn sie neu überschritten ist; der erste Durchlauf legt nur den Stand fest.
                if (rule.State is not null)
                {
                    var known = JsonSerializer.Deserialize<HashSet<int>>(rule.State) ?? [];
                    foreach (var usage in exceeded.Where(u => !known.Contains(u.License.Id)))
                        messages.Add(new Notification(L["Licence \"{0}\" exceeded: {1} installed, {2} owned", usage.License.Name, usage.Installed, usage.License.Owned],
                            L["\"{0}\" is installed on {1} computers, but only {2} licences are recorded.", usage.License.Name, usage.Installed, usage.License.Owned],
                            NotificationSeverity.Warning, Link(baseUrl, "licenses"))
                        {
                            Facts = [new NotificationFact(L["Installed"], usage.Installed.ToString(CultureInfo.CurrentCulture)), new NotificationFact(L["Licences owned"], usage.License.Owned.ToString(CultureInfo.CurrentCulture))],
                        });
                }
                var reported = messages.Count == 0 ? [] : exceeded.Where(u => !(JsonSerializer.Deserialize<HashSet<int>>(rule.State!) ?? []).Contains(u.License.Id)).Select(u => u.License.Id).ToList();
                string State(IReadOnlyCollection<int> undelivered) =>
                    JsonSerializer.Serialize(exceeded.Select(u => u.License.Id).Where(id => !undelivered.Select(i => reported[i]).Contains(id)).Order());
                return new Polled(messages, State([]), State);
            }
            default:
                return new Polled(messages, rule.State);
        }
    }

    /// <summary>Grenzwerte einer Prüfung in sinnvollen Bereichen; was die Art nicht nutzt, fällt weg.</summary>
    /// <exception cref="ArgumentException">Die Grenzwerte schließen jeden Fund aus.</exception>
    private AlertCheckSettings Normalize(AlertKind kind, AlertCheckSettings? input)
    {
        var s = input ?? AlertCheckSettings.Default(kind);
        var check = new AlertCheckSettings
        {
            Percent = AlertRule.UsesPercent(kind) ? Math.Clamp(s.Percent, 0, 100) : 0,
            Gigabytes = kind == AlertKind.DiskFull ? Math.Clamp(s.Gigabytes, 0, 100_000) : 0,
            Days = AlertRule.UsesDays(kind) ? Math.Clamp(s.Days, 1, 3650) : 0,
            SystemDriveOnly = kind == AlertKind.DiskFull && s.SystemDriveOnly,
            InCollection = AlertRule.IsComputerCheck(kind) && s.InCollection,
            Hours = kind == AlertKind.DeviceUnreachable ? Math.Clamp(s.Hours, 1, 24 * 30) : 0,
            Addresses = kind == AlertKind.SubnetFull ? Math.Clamp(s.Addresses, 0, 1_000_000) : 0,
            DeviceKinds = kind == AlertKind.DeviceUnreachable ? s.DeviceKinds : 0,
            Services = kind == AlertKind.ServiceStopped ? NameList(s.Services) : null,
            Exclude = kind == AlertKind.ServiceStopped ? NameList(s.Exclude) : null,
        };
        if (check.Services?.Length > 2000 || check.Exclude?.Length > 2000)
            throw new ArgumentException(L["The list of services is too long."]);
        if (kind == AlertKind.SubnetFull && check.Percent == 0 && check.Addresses == 0)
            throw new ArgumentException(L["Please enter a limit in percent or in addresses."]);
        if (kind == AlertKind.SupplyLow && check.Percent == 0)
            throw new ArgumentException(L["Please enter a limit in percent."]);
        if (kind == AlertKind.DeviceUnreachable && check.DeviceKinds == 0)
            throw new ArgumentException(L["Please choose at least one kind of device."]);
        if (kind == AlertKind.DiskFull && check.Percent == 0 && check.Gigabytes == 0)
            throw new ArgumentException(L["Please enter a limit in percent or in GB."]);
        if (kind == AlertKind.BatteryWorn && check.Percent == 0)
            throw new ArgumentException(L["Please enter a limit in percent."]);
        return check;
    }

    /// <summary>Die Rechner, für die eine Prüfung gilt; null = alle.</summary>
    private async Task<IReadOnlyCollection<int>?> ScopeAsync(AlertRule rule, CancellationToken ct) => rule.Check?.InCollection == true
        ? rule.CollectionId is { } id ? await collections.GetMemberIdsAsync(id, ct) : []
        : null;

    /// <summary>Eine Namensliste einheitlich: getrennt durch ", ", leere Einträge weg; null, wenn nichts bleibt.</summary>
    private static string? NameList(string? names)
    {
        var parts = (names ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join(", ", parts.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Wofür die Prüfung gilt; null bei Prüfungen, die keine Rechner betreffen.</summary>
    private async Task<string?> ScopeNameAsync(InventoryDbContext db, AlertRule rule, CancellationToken ct) => !AlertRule.IsComputerCheck(rule.Kind) ? null
        : rule.Check?.InCollection == true
        ? await db.Collections.Where(c => c.Id == rule.CollectionId).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "–"
        : L["All computers"];

    /// <summary>
    /// Ein Durchlauf einer Prüfung: Funde mit den offenen Problemen abgleichen, dann gebündelt melden, was neu, behoben oder
    /// zur Erinnerung fällig ist. Als gemeldet gilt nur, was ein Kanal angenommen hat; der Rest kommt beim nächsten Durchlauf.
    /// </summary>
    private async Task<(int Sent, string? Title)> CheckAsync(AlertRule rule, DateTime now, string? baseUrl, CancellationToken ct)
    {
        if (rule.CollectionMissing)
            return (0, null);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var scope = await ScopeAsync(rule, ct);
        var findings = await AlertChecks.FindAsync(db, rule, scope, now, L, ct, addresses);
        // Der erste Durchlauf (neue oder geänderte Regel) legt den Ausgangsstand fest.
        var first = rule.LastCheckedUtc is null;
        // Nach einer Änderung kommen keine Entwarnungen mehr zur alten Einstellung, auch wenn ihr Versand zuvor gescheitert war.
        if (first)
            await db.AlertProblems.Where(p => p.RuleId == rule.Id && p.ResolvedUtc != null && p.ResolvedNotifiedUtc == null).ExecuteDeleteAsync(ct);
        var open = (await db.AlertProblems.Where(p => p.RuleId == rule.Id && p.ResolvedUtc == null).ToListAsync(ct))
            .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var finding in findings)
        {
            if (open.Remove(finding.Key, out var problem))
            {
                (problem.Subject, problem.Detail, problem.Value, problem.Level) = (finding.Subject, finding.Detail, finding.Value, finding.Level);
                (problem.UsedPercent, problem.DataUtc, problem.LastSeenUtc, problem.Path) = (finding.UsedPercent, finding.DataUtc, now, finding.Path);
                continue;
            }
            db.AlertProblems.Add(new AlertProblem
            {
                RuleId = rule.Id, Key = finding.Key, ComputerId = finding.ComputerId, DeviceId = finding.DeviceId, Path = finding.Path, Subject = finding.Subject,
                Detail = finding.Detail, Value = finding.Value,
                Level = finding.Level, UsedPercent = finding.UsedPercent, DataUtc = finding.DataUtc, OpenedUtc = now, LastSeenUtc = now,
                NotifiedUtc = first && !rule.ReportExisting ? now : null,
            });
        }
        foreach (var gone in open.Values)
        {
            // Still schließen, was nie gemeldet war, was aus dem Geltungsbereich gefallen ist und was eine Änderung der Regel ausschließt.
            if (first || gone.NotifiedUtc is null || scope is not null && gone.ComputerId is { } id && !scope.Contains(id))
                db.AlertProblems.Remove(gone);
            else
            {
                gone.ResolvedUtc = now;
                gone.ResolvedNotifiedUtc = rule.SendResolved ? null : now;
            }
        }
        await db.SaveChangesAsync(ct);
        // Behobene bleiben eine Woche, dann ist ihre Geschichte erzählt. Eine Entwarnung, die noch niemand angenommen hat, bleibt bis zu
        // 30 Tage, damit die nächste angenommene Nachricht oder Sammelmail sie noch nennt.
        await db.AlertProblems.Where(p => p.RuleId == rule.Id && p.ResolvedUtc != null
                && (p.ResolvedNotifiedUtc != null && p.ResolvedUtc < now.AddDays(-7) || p.ResolvedUtc < now.AddDays(-30)))
            .ExecuteDeleteAsync(ct);

        // Tagesregeln melden nur in der Sammelmail (DigestAsync).
        if (rule.DigestMinutes is not null)
            return (0, null);
        var problems = await db.AlertProblems.Where(p => p.RuleId == rule.Id && (p.ResolvedUtc == null || p.ResolvedNotifiedUtc == null)).ToListAsync(ct);
        var remindBefore = now.AddHours(-rule.ReminderHours);
        var batches = new List<(ProblemMessage Kind, List<AlertProblem> Problems)>
        {
            (ProblemMessage.New, problems.Where(p => p.ResolvedUtc == null && p.NotifiedUtc == null).ToList()),
            (ProblemMessage.Resolved, problems.Where(p => p.ResolvedUtc != null && p.NotifiedUtc != null).ToList()),
            (ProblemMessage.Reminder, rule.ReminderHours <= 0 ? [] :
                problems.Where(p => p.ResolvedUtc == null && p.NotifiedUtc != null && (p.RemindedUtc ?? p.NotifiedUtc) <= remindBefore).ToList()),
        };
        var channelIds = rule.Channels.Count == 0 ? null : rule.Channels.Select(c => c.Id).ToList();
        var scopeName = await ScopeNameAsync(db, rule, ct);
        var (sent, title) = (0, (string?)null);
        foreach (var (kind, batch) in batches.Where(b => b.Problems.Count > 0))
        {
            var message = Message(rule, kind, batch, scopeName, now, baseUrl);
            if (!Delivered(await notifications.SendAsync(message, channelIds, ct)))
                continue;
            foreach (var problem in batch)
            {
                if (kind == ProblemMessage.New)
                    problem.NotifiedUtc = now;
                else if (kind == ProblemMessage.Resolved)
                    problem.ResolvedNotifiedUtc = now;
                else
                    problem.RemindedUtc = now;
            }
            (sent, title) = (sent + 1, message.Title);
        }
        await db.SaveChangesAsync(ct);
        return (sent, title);
    }

    private enum ProblemMessage { New, Resolved, Reminder }

    /// <summary>Der letzte Termin einer täglichen Uhrzeit (Minuten nach Mitternacht, Serverzeit) bis jetzt, in UTC.</summary>
    private DateTime LastSlot(DateTime nowUtc, int minutes)
    {
        var zone = time.LocalTimeZone;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
        var slot = local.Date.AddMinutes(minutes);
        if (slot > local)
            slot = slot.AddDays(-1);
        slot = DateTime.SpecifyKind(slot, DateTimeKind.Unspecified);
        // Eine Uhrzeit, die es wegen der Zeitumstellung nicht gibt, fällt auf die Stunde danach; eine, die es zweimal gibt, gilt beim
        // ersten Mal (ConvertTimeToUtc nähme das zweite, und der Termin läge während der ersten Stunde in der Zukunft).
        if (zone.IsInvalidTime(slot))
            slot = slot.AddHours(1);
        var utc = zone.IsAmbiguousTime(slot)
            ? DateTime.SpecifyKind(slot - zone.GetAmbiguousTimeOffsets(slot).Max(), DateTimeKind.Utc)
            : TimeZoneInfo.ConvertTimeToUtc(slot, zone);
        // Ein Termin in der Zukunft hielte die Sammelmail bis dahin fällig, sie ginge bei jedem Durchlauf wieder hinaus.
        return utc <= nowUtc ? utc : utc.AddDays(-1);
    }

    /// <summary>
    /// Sammelmail: Tagesregeln, deren Uhrzeit seit ihrer letzten Sammelmail gekommen ist, gehen je gleicher Kanalwahl in eine
    /// Nachricht – eine Zeile je Regel mit den offenen Problemen, dazu was seitdem neu und behoben ist. Ohne Annahme durch einen
    /// Kanal bleibt alles fällig und kommt beim nächsten Durchlauf.
    /// </summary>
    private async Task<int> DigestAsync(List<AlertRule> rules, DateTime now, string? baseUrl, CancellationToken ct)
    {
        var due = rules.Where(r => AlertRule.IsCheck(r.Kind) && r.DigestMinutes is { } minutes && r.LastCheckedUtc is not null && !r.CollectionMissing
            && LastSlot(now, minutes) > (r.LastDigestUtc ?? r.CreatedUtc)).ToList();
        if (due.Count == 0)
            return 0;
        var sent = 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Eine Sammelmail je Uhrzeit und Kanalwahl, auch wenn nach einem Ausfall mehrere Uhrzeiten zugleich fällig sind.
        foreach (var group in due.GroupBy(r => $"{r.DigestMinutes}|{string.Join(",", r.Channels.Select(c => c.Id).Order())}"))
        {
            var ids = group.Select(r => r.Id).ToList();
            var problems = await db.AlertProblems.Where(p => ids.Contains(p.RuleId) && (p.ResolvedUtc == null || p.ResolvedNotifiedUtc == null && p.NotifiedUtc != null))
                .ToListAsync(ct);
            var rows = new List<(NotificationRow Row, int Open)>();
            foreach (var rule in group)
            {
                var own = problems.Where(p => p.RuleId == rule.Id).ToList();
                var open = own.Where(p => p.ResolvedUtc == null).ToList();
                var (added, resolved) = (open.Count(p => p.NotifiedUtc == null), own.Count(p => p.ResolvedUtc != null));
                if (open.Count == 0 && resolved == 0)
                    continue;
                var changes = string.Join(", ", new[] { added > 0 ? L["{0} new", added].Value : null, resolved > 0 ? L["{0} resolved", resolved].Value : null }.OfType<string>());
                rows.Add((new NotificationRow(rule.Name, Link(baseUrl, $"notifications?tab=problems&rule={rule.Id}"),
                    string.IsNullOrEmpty(changes) ? AlertChecks.Problem(rule.Kind, L) : $"{AlertChecks.Problem(rule.Kind, L)} ({changes})",
                    L["{0} open", open.Count], open.Count == 0 ? NotificationSeverity.Resolved : open.Max(p => p.Level)), open.Count));
            }
            var delivered = true;
            string? title = null;
            if (rows.Count > 0)
            {
                var ordered = rows.OrderByDescending(r => r.Row.Level == NotificationSeverity.Resolved ? -1 : (int)r.Row.Level).ThenBy(r => r.Row.Name).ToList();
                var openLevels = problems.Where(p => p.ResolvedUtc == null).Select(p => p.Level).ToList();
                var message = new Notification(L["What needs attention today"],
                    L["Daily summary of the checks that report once a day: {0} open problems.", rows.Sum(r => r.Open)],
                    openLevels.Count == 0 ? NotificationSeverity.Resolved : openLevels.Max(), Link(baseUrl, "notifications?tab=problems"))
                {
                    RuleLink = Link(baseUrl, "notifications?tab=rules"),
                    Table = Table(L["Check"], L["Problem"], L["Open"], ordered.Select(r => r.Row)),
                    Note = L["New since the last summary: {0} · resolved: {1}", problems.Count(p => p.ResolvedUtc == null && p.NotifiedUtc == null),
                        problems.Count(p => p.ResolvedUtc != null)],
                };
                var channelIds = group.First().Channels.Count == 0 ? null : group.First().Channels.Select(c => c.Id).ToList();
                delivered = Delivered(await notifications.SendAsync(message, channelIds, ct));
                title = message.Title;
            }
            if (!delivered)
                continue;
            // Was in der Sammelmail stand, gilt als gemeldet: Wechselt die Regel auf "sofort", kommt es nicht noch einmal.
            foreach (var problem in problems)
            {
                if (problem.ResolvedUtc is null)
                    problem.NotifiedUtc ??= now;
                else
                    problem.ResolvedNotifiedUtc = now;
            }
            await db.SaveChangesAsync(ct);
            await db.AlertRules.Where(r => ids.Contains(r.Id)).ExecuteUpdateAsync(s => s.SetProperty(r => r.LastDigestUtc, now), ct);
            if (title is not null)
            {
                await db.AlertRules.Where(r => ids.Contains(r.Id)).ExecuteUpdateAsync(s => s.SetProperty(r => r.LastFiredUtc, now).SetProperty(r => r.LastMessage, title), ct);
                sent++;
            }
        }
        return sent;
    }

    /// <summary>Eine Nachricht über mehrere Probleme einer Prüfung, mit einer Zeile je Problem.</summary>
    private Notification Message(AlertRule rule, ProblemMessage kind, IReadOnlyList<AlertProblem> problems, string? scopeName, DateTime now, string? baseUrl)
    {
        var name = AlertChecks.Problem(rule.Kind, L);
        // Der Schlüssel beginnt mit dem Betroffenen (c12, d5, s3, h7); Namen sind nicht eindeutig, etwa gleichnamige Hosts zweier Verwaltungen.
        var affected = problems.Select(p => p.Key.Split('/')[0]).Distinct().Count();
        var what = affected == 1 ? $"{name}: {problems[0].Subject}" : AlertChecks.Several(rule.Kind, name, affected, L);
        var (detailHeader, valueHeader) = AlertChecks.Headers(rule.Kind, L);
        var ordered = problems.OrderByDescending(p => p.Level).ThenBy(p => p.Subject, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Detail, StringComparer.CurrentCultureIgnoreCase).ToList();
        var resolved = kind == ProblemMessage.Resolved;
        var rows = ordered.Select(p => new NotificationRow(p.Subject, Link(baseUrl, p.Path ?? (p.ComputerId is { } id ? $"computers/{id}" : null)), p.Detail,
            resolved ? AlertChecks.Age((p.ResolvedUtc ?? now) - p.OpenedUtc, L) : p.Value, resolved ? NotificationSeverity.Resolved : p.Level,
            resolved ? null : p.UsedPercent));
        var dated = problems.Where(p => p.DataUtc is not null).Select(p => now - p.DataUtc!.Value).ToList();
        string? note = null;
        if (AlertChecks.UsesScanData(rule.Kind) && dated.Count > 0)
        {
            var (newest, oldest) = (AlertChecks.Age(dated.Min(), L), AlertChecks.Age(dated.Max(), L));
            note = newest == oldest ? L["As of the last scan, {0} ago.", newest] : L["As of the last scan of each computer, {0} to {1} ago.", newest, oldest];
        }
        return new Notification(
            kind switch { ProblemMessage.Resolved => L["{0} – resolved", what], ProblemMessage.Reminder => L["{0} – still open", what], _ => what },
            kind switch
            {
                ProblemMessage.Resolved => L["The check no longer finds these problems."],
                ProblemMessage.Reminder => L["These problems are still open."] + " " + AlertChecks.Intro(rule, L),
                _ => AlertChecks.Intro(rule, L),
            },
            resolved ? NotificationSeverity.Resolved : ordered[0].Level,
            Link(baseUrl, rule.Id == 0 ? "notifications?tab=problems" : $"notifications?tab=problems&rule={rule.Id}"))
        {
            Rule = rule.Name,
            RuleLink = Link(baseUrl, "notifications?tab=rules"),
            Facts = scopeName is null ? [] : [new NotificationFact(L["Applies to"], scopeName)],
            Table = Table(AlertChecks.SubjectHeader(rule.Kind, L), detailHeader, resolved ? L["Open for"] : valueHeader, rows),
            Note = note,
        };
    }

    /// <summary>Was eine Prüfung jetzt finden würde, ohne etwas zu speichern; für die Vorschau beim Bearbeiten.</summary>
    /// <param name="InScope">Rechner im Geltungsbereich; null bei Prüfungen, die keine Rechner betreffen.</param>
    /// <param name="NotScanned">Davon ohne Scan in den letzten sieben Tagen: Für sie kennt die Prüfung nur alte Daten.</param>
    public sealed record CheckPreview(List<AlertFinding> Findings, int? InScope, int? NotScanned);

    public async Task<CheckPreview> PreviewAsync(AlertRule rule, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var draft = Draft(rule);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var scope = await ScopeAsync(draft, ct);
        var findings = await AlertChecks.FindAsync(db, draft, scope, now, L, ct, addresses);
        if (!AlertRule.IsComputerCheck(draft.Kind))
            return new CheckPreview(findings, null, null);
        var computers = db.Computers.AsNoTracking();
        if (scope is not null)
        {
            var ids = scope.ToList();
            computers = computers.Where(c => ids.Contains(c.Id));
        }
        var weekAgo = now.AddDays(-7);
        return new CheckPreview(findings, await computers.CountAsync(ct), await computers.CountAsync(c => c.LastScanUtc == null || c.LastScanUtc < weekAgo, ct));
    }

    /// <summary>Schickt die Nachricht, die die Prüfung jetzt über neue Probleme schicken würde, mit echten Daten an die Kanäle.</summary>
    public async Task<List<NotificationResult>> SendPreviewAsync(AlertRule rule, IReadOnlyCollection<int> channelIds, CancellationToken ct = default)
    {
        var draft = Draft(rule);
        var preview = await PreviewAsync(draft, ct);
        if (preview.Findings.Count == 0)
            return [];
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var problems = preview.Findings.Select(f => new AlertProblem
        {
            Key = f.Key, ComputerId = f.ComputerId, DeviceId = f.DeviceId, Path = f.Path, Subject = f.Subject, Detail = f.Detail, Value = f.Value, Level = f.Level,
            UsedPercent = f.UsedPercent,
            DataUtc = f.DataUtc, OpenedUtc = now, LastSeenUtc = now,
        }).ToList();
        var message = Message(draft, ProblemMessage.New, problems, await ScopeNameAsync(db, draft, ct), now, await settings.GetLinkBaseAsync(ct));
        return await notifications.SendAsync(message with { Title = L["Preview: {0}", message.Title] }, channelIds.Count == 0 ? null : channelIds.ToList(), ct);
    }

    /// <summary>Die Regel so, wie sie gespeichert würde, aber ohne Prüfung der Pflichtangaben.</summary>
    private static AlertRule Draft(AlertRule rule) => new()
    {
        Id = rule.Id, Name = string.IsNullOrWhiteSpace(rule.Name) ? "–" : rule.Name.Trim(), Kind = rule.Kind, CollectionId = rule.CollectionId,
        Check = rule.Check ?? AlertCheckSettings.Default(rule.Kind),
    };

    /// <summary>Offene Probleme aller eingeschalteten Prüfungen, die schwersten zuerst.</summary>
    public async Task<List<AlertProblem>> ListProblemsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.AlertProblems.AsNoTracking().Include(p => p.Rule).Where(p => p.ResolvedUtc == null && p.Rule!.Enabled)
            .OrderByDescending(p => p.Level).ThenBy(p => p.Subject).ThenBy(p => p.Detail).ToListAsync(ct);
    }

    /// <summary>Zahl der offenen Probleme je Regel.</summary>
    public async Task<Dictionary<int, int>> OpenCountsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.AlertProblems.Where(p => p.ResolvedUtc == null).GroupBy(p => p.RuleId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
    }

    /// <summary>Ab wann eine Regel hinsieht: ab dem zuletzt Gesehenen; <see cref="SaveAsync"/> setzt den Beginn auf den Zeitpunkt des Anlegens.</summary>
    private static DateTime Since(AlertRule rule, DateTime now) =>
        DateTime.TryParse(rule.State, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since) ? since : now;

    private static string Stamp(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Die ersten <see cref="MaxNames"/> Zeilen; der Rest wird nur gezählt.</summary>
    /// <param name="total">Wie viele Zeilen es insgesamt gibt, wenn die Abfrage schon nach <see cref="MaxNames"/> aufgehört hat.</param>
    private static NotificationTable Table(string nameHeader, string? detailHeader, string? valueHeader, IEnumerable<NotificationRow> rows, int? total = null)
    {
        var all = rows.ToList();
        var shown = all.Take(MaxNames).ToList();
        return new NotificationTable(nameHeader, detailHeader, valueHeader, shown, Math.Max(0, (total ?? all.Count) - shown.Count));
    }

    /// <summary>Fehlertexte in einer Zeile und so kurz, dass die Tabelle lesbar bleibt; der volle Text steht in Inventory.</summary>
    private static string Shorten(string text)
    {
        var line = NotificationFormat.OneLine(text);
        return line.Length <= 120 ? line : line[..119] + "…";
    }

    private static string? Link(string? baseUrl, string? path) => string.IsNullOrEmpty(baseUrl) || path is null ? null : $"{baseUrl}/{path}";
}
