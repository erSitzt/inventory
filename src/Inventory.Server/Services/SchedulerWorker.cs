using Inventory.Data.Services;

namespace Inventory.Server.Services;

/// <summary>Takt für alles Zeitgesteuerte: fällige Zeitpläne, Nachholen von Offline-Rechnern, Heartbeat, AD-, vCenter- und XCP-ng-Abgleich, IP-Subnetze, Datensicherung.</summary>
public sealed class SchedulerWorker(ScheduleService schedules, DeploymentService deployments, AdSyncService adSync, HypervisorSyncService hypervisors, IpAddressService ipAddresses, HeartbeatService heartbeat, BackupService backups, InventoryStore inventory, AuditService audit, SettingsService settings, UpdateService updates, CatalogService catalog, TrendService trends, AgentService agents, Inventory.Core.Abstractions.IAlertSink alertSink, Microsoft.Extensions.Localization.IStringLocalizer<Inventory.Core.SharedResource> L, ILogger<SchedulerWorker> logger, IServiceProvider services) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HistoryRetention = TimeSpan.FromDays(730);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastRetry = DateTime.MinValue;
        var lastBackupAlert = DateTime.MinValue;
        using var timer = new PeriodicTimer(Tick);
        do
        {
            try
            {
                await schedules.RunDueAsync(stoppingToken);
                await deployments.ResumeRebootedAsync(stoppingToken);
                await deployments.ReleasePilotsAsync(stoppingToken);
                await deployments.ResumeDeferredAsync(stoppingToken);
                // Geweckte Rechner werden nachgeholt, sobald sie Zeit zum Hochfahren hatten.
                if (DateTime.UtcNow - lastRetry >= RetryInterval || deployments.TakeWakeRecheck(DateTime.UtcNow))
                {
                    lastRetry = DateTime.UtcNow;
                    await deployments.RetryWaitingAsync(stoppingToken);
                }
                await heartbeat.RunIfDueAsync(stoppingToken);
                await adSync.SyncIfDueAsync(stoppingToken);
                foreach (var (manager, synced) in await hypervisors.SyncDueAsync(stoppingToken))
                    await audit.LogAsync(Inventory.Core.Model.AuditActor.System("(automatic)"), $"{HypervisorSyncService.Name(manager.Kind)} synchronized",
                        $"{manager.Name}: {synced.Hosts} hosts, {synced.VirtualMachines} virtual machines, {synced.Matched} matched", stoppingToken);
                // Die Prüfung der Subnetze kann eine Weile dauern und läuft deshalb neben dem Takt.
                if (ipAddresses.Current is null)
                    _ = Task.Run(() => ScanSubnetsAsync(stoppingToken), CancellationToken.None);
                foreach (var expired in await ipAddresses.CleanupReservationsAsync(stoppingToken))
                    await audit.LogAsync(Inventory.Core.Model.AuditActor.System("(automatic)"), "IP reservation expired", $"{expired.Address}{(expired.Note is null ? "" : $": {expired.Note}")}", stoppingToken);
                await updates.CheckAsync(force: false, stoppingToken);
                await updates.ReportPreviousAsync(startup: false, stoppingToken);
                await updates.ApplyIfDueAsync(stoppingToken);
                await catalog.UpdateDueAsync(stoppingToken);
                if (await agents.CloseExpiredPublicDownloadAsync(stoppingToken))
                    await audit.LogAsync(Inventory.Core.Model.AuditActor.System("(automatic)"), "Setting changed", "Download page without sign-in: closed after its period", stoppingToken);
                // Einmal täglich die Kennzahlen der Übersicht festhalten (der erste Takt des Tages).
                await trends.TakeIfDueAsync(stoppingToken);
                var backedUp = false;
                try
                {
                    backedUp = await backups.BackupIfDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Die Sicherung wird bei jedem Takt erneut versucht; gemeldet wird sie höchstens stündlich.
                    logger.LogError(ex, "Backup failed");
                    if (DateTime.UtcNow - lastBackupAlert >= TimeSpan.FromHours(1))
                    {
                        lastBackupAlert = DateTime.UtcNow;
                        alertSink.Raise(new(Inventory.Core.Model.AlertKind.BackupFailed, L["Database backup failed"], ex.Message, "settings/data"));
                    }
                }
                // Einmal täglich, zusammen mit der Sicherung: Verlauf auf die Aufbewahrungsfrist kürzen.
                if (backedUp)
                {
                    await inventory.CleanupChangesAsync(HistoryRetention, stoppingToken);
                    await audit.CleanupAsync(await settings.GetAuditRetentionDaysAsync(stoppingToken), stoppingToken);
                    await deployments.CleanupAsync(await settings.GetDeploymentRetentionDaysAsync(stoppingToken), stoppingToken);
                    // Nur wenn der KI-Chat eingeschaltet ist; sonst gibt es den Dienst nicht.
                    if (services.GetService<ChatHistoryService>() is { } chats)
                        await chats.CleanupAsync(await settings.GetChatRetentionDaysAsync(stoppingToken), stoppingToken);
                    await backups.OptimizeAsync(busy: deployments.AnyRunning, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Ein Fehler in einem Durchlauf darf den Takt nicht beenden.
                logger.LogError(ex, "Error in the scheduler");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).AsTask().ContinueWith(t => t.IsCompletedSuccessfully && t.Result, TaskScheduler.Default));
    }

    private async Task ScanSubnetsAsync(CancellationToken ct)
    {
        try
        {
            await ipAddresses.ScanDueAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "IP address scan failed");
        }
    }
}
