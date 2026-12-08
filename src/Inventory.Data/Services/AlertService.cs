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
    AlertQueue queue, SettingsService settings, TimeProvider time, IStringLocalizer<SharedResource>? localizer = null, LicenseService? licenses = null)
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

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rule = input.Id == 0 ? null : await db.AlertRules.Include(r => r.Channels).FirstOrDefaultAsync(r => r.Id == input.Id, ct) ?? throw new KeyNotFoundException(L["Rule {0} not found", input.Id]);
        if (rule is null)
        {
            rule = new AlertRule { Name = input.Name.Trim(), CreatedUtc = time.GetUtcNow().UtcDateTime };
            db.AlertRules.Add(rule);
        }
        var collectionId = AlertRule.NeedsCollection(input.Kind) ? input.CollectionId : null;
        var threshold = AlertRule.NeedsThreshold(input.Kind) ? input.Threshold : null;
        if (input.Id == 0 || rule.Kind != input.Kind || rule.CollectionId != collectionId || rule.Threshold != threshold)
        {
            // Regeln, die auf Neues achten, sehen ab jetzt hin: nichts Älteres wird nachgemeldet, und nichts geht bis zum ersten Durchlauf verloren.
            rule.State = input.Kind is AlertKind.DeploymentFailed or AlertKind.NewComputer or AlertKind.NewDevice ? Stamp(time.GetUtcNow().UtcDateTime) : null;
            rule.LastCheckedUtc = null;
        }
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
            var ruleLink = Link(baseUrl, "notifications");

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
                var count = await db.Computers.CountAsync(c => c.LastScanError != null, ct);
                var above = count >= rule.Threshold;
                if (above && rule.State == bool.FalseString)
                {
                    var failed = await db.Computers.AsNoTracking().Where(c => c.LastScanError != null).OrderBy(c => c.Name)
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
