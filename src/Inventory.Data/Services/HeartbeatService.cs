using System.Globalization;
using Inventory.Core.Model;

using Inventory.Core;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace Inventory.Data.Services;

/// <param name="ScanStale">Nach der Prüfung Rechner scannen, die online sind und deren letzter erfolgreicher Scan älter als <paramref name="ScanStaleHours"/> ist.</param>
public sealed record HeartbeatSettings(bool Enabled, int IntervalMinutes, DateTime? LastRunUtc, string? LastResult, bool ScanStale, int ScanStaleHours);

/// <summary>
/// Heartbeat: prüft in festen Abständen die Erreichbarkeit aller Rechner, damit der Online-Status nicht erst beim nächsten
/// Scan oder Klick aktuell wird. Rechner mit Namensauffälligkeiten (ein anderer Rechner antwortet, Reverse-DNS nennt einen
/// anderen Namen) bleiben außen vor: dort würde die Prüfung nur die falsche Maschine anpingen.
/// Auf Wunsch scannt er danach die Rechner, die online sind, deren letzter erfolgreicher Scan aber zu alt ist: wer beim
/// nächtlichen Scan aus oder unterwegs war, wird nachgeholt, sobald er wieder da ist.
/// </summary>
/// <param name="scans">Für den Scan veralteter Rechner; ohne (in Tests) wird nur geprüft.</param>
public sealed class HeartbeatService(ComputerService computers, SettingsService settings, TimeProvider time, IStringLocalizer<SharedResource>? localizer = null,
    ScanService? scans = null, ILogger<HeartbeatService>? logger = null)
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;

    public const int DefaultIntervalMinutes = 5;
    public const int DefaultScanStaleHours = 24;
    public const int MaxScanStaleHours = 30 * 24;

    /// <summary>
    /// Scheiterte der letzte Versuch nur daran, dass der Rechner nicht erreichbar war (aus, DNS, VPN), und meldet ihn der
    /// Heartbeat jetzt online, wird er nach dieser Pause erneut gescannt; nach jedem anderen Fehler (Zugriff verweigert,
    /// gesperrt …) erst, wenn die eingestellte Zeit wieder um ist, damit derselbe Fehler nicht bei jeder Prüfung auftaucht.
    /// </summary>
    public static readonly TimeSpan RetryUnreachableAfter = TimeSpan.FromMinutes(30);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private Task _scanning = Task.CompletedTask;

    /// <summary>Die zuletzt gestarteten Scans; für Tests, die auf ihr Ende warten.</summary>
    internal Task Scanning => _scanning;

    public async Task<HeartbeatSettings> GetSettingsAsync(CancellationToken ct = default) => new(
        await settings.GetAsync(SettingKeys.HeartbeatEnabled, ct) == bool.TrueString,
        int.TryParse(await settings.GetAsync(SettingKeys.HeartbeatIntervalMinutes, ct), out var minutes) && minutes > 0 ? minutes : DefaultIntervalMinutes,
        DateTime.TryParse(await settings.GetAsync(SettingKeys.HeartbeatLastRunUtc, ct), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last) ? last : null,
        await settings.GetAsync(SettingKeys.HeartbeatLastResult, ct),
        await settings.GetAsync(SettingKeys.HeartbeatScanStale, ct) == bool.TrueString,
        int.TryParse(await settings.GetAsync(SettingKeys.HeartbeatScanStaleHours, ct), out var hours) && hours > 0 ? Math.Min(hours, MaxScanStaleHours) : DefaultScanStaleHours);

    public async Task SaveSettingsAsync(bool enabled, int intervalMinutes, bool scanStale, int scanStaleHours, CancellationToken ct = default)
    {
        await settings.SetAsync(SettingKeys.HeartbeatEnabled, enabled.ToString(), ct);
        await settings.SetAsync(SettingKeys.HeartbeatIntervalMinutes, Math.Clamp(intervalMinutes, 1, 24 * 60).ToString(CultureInfo.InvariantCulture), ct);
        await settings.SetAsync(SettingKeys.HeartbeatScanStale, scanStale.ToString(), ct);
        await settings.SetAsync(SettingKeys.HeartbeatScanStaleHours, Math.Clamp(scanStaleHours, 1, MaxScanStaleHours).ToString(CultureInfo.InvariantCulture), ct);
    }

    /// <summary>Rechner, die der Heartbeat prüft: alle ohne Namensauffälligkeit.</summary>
    public static bool Eligible(Computer computer) => !computer.NameMismatch && !computer.ReverseDnsMismatch;

    /// <summary>
    /// Ob der Heartbeat den (gerade geprüften) Rechner scannt: er ist online, sein letzter erfolgreicher Scan ist älter als
    /// <paramref name="staleAfter"/> (oder es gab noch keinen), und ein gescheiterter letzter Versuch liegt lange genug zurück.
    /// </summary>
    public static bool ScanDue(Computer computer, DateTime now, TimeSpan staleAfter)
    {
        if (!computer.IsOnline || !Eligible(computer) || computer.LastScanUtc is { } last && now - last < staleAfter)
            return false;
        if (computer.LastScanError is null || computer.LastScanAttemptUtc is not { } attempt)
            return true;
        return now - attempt >= (WasUnreachable(computer.LastScanFailure) ? RetryUnreachableAfter : staleAfter);
    }

    /// <summary>Der Rechner war beim Versuch nicht zu erreichen; das ist vorbei, wenn der Heartbeat ihn online sieht.</summary>
    private static bool WasUnreachable(ScanFailure? kind) => kind is ScanFailure.Offline or ScanFailure.NotInDns or ScanFailure.AddressTaken
        or ScanFailure.VpnUnreachable or ScanFailure.VpnAddressTaken or ScanFailure.AgentOffline or ScanFailure.AgentBusy;

    /// <summary>Prüft, wenn der Heartbeat aktiv und das Intervall abgelaufen ist; liefert true, wenn ein Lauf stattfand.</summary>
    public async Task<bool> RunIfDueAsync(CancellationToken ct = default)
    {
        var current = await GetSettingsAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        if (!current.Enabled || (current.LastRunUtc is { } last && now - last < TimeSpan.FromMinutes(current.IntervalMinutes)))
            return false;
        await RunAsync(ct);
        return true;
    }

    /// <summary>Prüft sofort alle geeigneten Rechner und startet, falls eingestellt, die fälligen Scans; läuft nie doppelt.</summary>
    /// <param name="ct">Bricht auch die gestarteten Scans ab (Server fährt herunter).</param>
    public async Task<string> RunAsync(CancellationToken ct = default)
    {
        if (!await _lock.WaitAsync(0, ct))
            return L["already running"];
        try
        {
            var all = await computers.ListAsync(ct);
            var ids = all.Where(Eligible).Select(c => c.Id).ToList();
            var skipped = all.Count - ids.Count;
            var online = ids.Count == 0 ? 0 : await computers.ProbeAsync(ids, ct);
            var result = L["{0} computers checked, {1} online", ids.Count, online] + (skipped > 0 ? ", " + L["{0} skipped due to name anomaly", skipped] : "");
            var current = await GetSettingsAsync(ct);
            if (current.ScanStale && scans is not null && online > 0)
                result += await StartScansAsync(TimeSpan.FromHours(current.ScanStaleHours), ct);
            await settings.SetAsync(SettingKeys.HeartbeatLastRunUtc, time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture), ct);
            await settings.SetAsync(SettingKeys.HeartbeatLastResult, result, ct);
            return result;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Startet die Scans der fälligen Rechner neben dem Takt (sie dauern länger als die Prüfung), die ältesten zuerst.
    /// Laufen die vorigen noch, kommt niemand dazu: wer übrig bleibt, ist bei der nächsten Prüfung dran.
    /// </summary>
    private async Task<string> StartScansAsync(TimeSpan staleAfter, CancellationToken ct)
    {
        if (!_scanning.IsCompleted)
            return ", " + L["scans of the previous check still running"];
        var now = time.GetUtcNow().UtcDateTime;
        // Neu geladen: die Prüfung hat den Online-Status gerade erst geschrieben.
        var due = (await computers.ListAsync(ct))
            .Where(c => ScanDue(c, now, staleAfter))
            .OrderBy(c => c.LastScanUtc ?? DateTime.MinValue)
            .Select(c => c.Id)
            .ToList();
        if (due.Count == 0)
            return "";
        _scanning = Task.Run(async () =>
        {
            try
            {
                await scans!.ScanAsync(due, null, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                // Das Ergebnis jedes einzelnen Scans steht im Verlauf des Rechners; hier landet nur, was den ganzen Lauf abbricht.
                logger?.LogError(ex, "Heartbeat scans failed");
            }
        }, CancellationToken.None);
        return ", " + L["{0} scans started", due.Count];
    }
}
