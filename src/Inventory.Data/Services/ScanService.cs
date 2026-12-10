using Inventory.Contracts;

using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <param name="MismatchedName">Gesetzt, wenn der Rechner sich mit einem anderen Namen gemeldet hat als eingetragen.</param>
/// <param name="Failure">Warum der Scan nicht geklappt hat; null bei Erfolg oder wenn er abgebrochen wurde.</param>
public sealed record ScanOutcome(int ComputerId, bool Success, string? Error, string? MismatchedName = null, ScanFailureInfo? Failure = null);

/// <summary>Führt Inventar-Scans aus und speichert die Ergebnisse.</summary>
/// <param name="custom">Eigene Inventarfelder der Plugins; ihre Skripte laufen nach einem erfolgreichen Scan.</param>
/// <param name="probe">Prüft nach einem Fehlschlag, wer unter der Adresse des Rechners antwortet; ohne (in Tests) zählt nur, was der Transport meldet.</param>
public sealed class ScanService(RemoteJobService jobs, InventoryStore store, IStringLocalizer<SharedResource>? localizer = null, CustomValueService? custom = null,
    IHostProbe? probe = null, ComputerService? computers = null, SettingsService? settings = null)
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;

    private const int MaxParallelScans = 16;

    public async Task<ScanOutcome> ScanAsync(int computerId, CancellationToken ct = default)
    {
        var job = new JobManifest { Steps = [new JobStep { Name = "Inventar-Scan", Type = StepType.InventoryScan, TimeoutSeconds = 300 }] };
        var started = DateTime.UtcNow;
        var result = await jobs.RunAsync(computerId, job, null, ct);

        if (result is { Success: true, Inventory: not null })
        {
            var mismatch = await store.SaveAsync(computerId, result.Inventory, started, job.JobId, ct);
            // Nur auf dem richtigen Rechner: meldet sich ein anderer, gehören seine Werte nicht zu diesem Eintrag.
            // Die Skripte sind PowerShell: auf einem Mac laufen sie nicht.
            if (!mismatch && result.Inventory.Platform != AgentPlatforms.MacOS)
                await RunScriptsAsync(computerId, ct);
            return new ScanOutcome(computerId, true, null, mismatch ? result.Inventory.ComputerName : null);
        }

        var error = result.Error ?? result.Steps.FirstOrDefault(s => s.Error is not null)?.Error ?? L["The scan returned no data"];
        // Ein abgebrochener Lauf (Server fährt herunter, Zeitplan beendet) sagt nichts über den Rechner: nichts festhalten.
        if (ct.IsCancellationRequested)
            return new ScanOutcome(computerId, false, error);
        var failure = await ClassifyAsync(computerId, result.DeliveryFailure, ct);
        // Hat ein anderer Rechner den Scan ausgeführt (RemoteJobService), nennt sein Inventar ihn sicherer als die Prüfung danach.
        var answered = result.DeliveryFailure == DeliveryFailure.WrongTarget ? result.Inventory?.ComputerName : null;
        if (answered is not null && failure.Kind is ScanFailure.AddressTaken or ScanFailure.VpnAddressTaken)
            failure = failure with { AnsweringName = answered };
        await store.SaveErrorAsync(computerId, error, failure, started, job.JobId, answered, CancellationToken.None);
        return new ScanOutcome(computerId, false, error, answered, failure);
    }

    /// <summary>
    /// Die Ursache eines gescheiterten Scans. Hat der Job den Rechner nicht erreicht, zeigt eine kurze Prüfung, ob er
    /// schlicht aus ist oder unter seiner Adresse inzwischen ein anderer Rechner sitzt (veralteter DNS-Eintrag, VPN).
    /// </summary>
    private async Task<ScanFailureInfo> ClassifyAsync(int computerId, DeliveryFailure? delivery, CancellationToken ct)
    {
        var computer = computers is null ? null : await computers.GetAsync(computerId, ct);
        if (computer is null)
            return ScanFailures.Classify(null, delivery, null, VpnRanges.None);
        var vpn = settings is null ? VpnRanges.None : await settings.GetVpnRangesAsync(ct);
        ComputerProbeResult? checkedAddress = null;
        if (probe is not null && !computer.IsMac && delivery is not (null or DeliveryFailure.AgentNotConnected or DeliveryFailure.AgentlessDisabled))
        {
            try
            {
                checkedAddress = await probe.ProbeComputerAsync(computer, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Ohne Prüfung bleibt es bei dem, was der Transport gemeldet hat.
            }
        }
        return ScanFailures.Classify(computer, delivery, checkedAddress, vpn);
    }

    /// <summary>
    /// Die Inventarskripte der Plugins als zweiter Auftrag, ein PowerShell-Schritt je Skript. Als normale Schritte gilt für sie
    /// die Prüfung des Zielnamens (RemoteJobService); ein fehlgeschlagenes Skript hält die übrigen nicht auf.
    /// </summary>
    private async Task RunScriptsAsync(int computerId, CancellationToken ct)
    {
        if (custom is null || custom.Scripts.Count == 0)
            return;
        var scripts = custom.Scripts;
        var job = new JobManifest
        {
            Steps = [.. scripts.Select(s => new JobStep { Name = s.Name, Type = StepType.PowerShell, Script = s.Script, TimeoutSeconds = s.TimeoutSeconds, ContinueOnError = true })],
        };
        var result = await jobs.RunAsync(computerId, job, null, ct);
        for (var i = 0; i < scripts.Count; i++)
        {
            var step = result.Steps.FirstOrDefault(s => s.Index == i);
            var error = step is null ? result.Error ?? L["The script did not run"]
                : step.Status != StepStatus.Succeeded ? step.Error ?? L["The script failed (exit code {0})", step.ExitCode ?? -1]
                : null;
            await custom.ApplyScriptAsync(computerId, scripts[i], step?.Output, error, ct);
        }
    }

    /// <param name="onCompleted">Wird je Rechner aus einem Hintergrund-Thread aufgerufen.</param>
    public async Task<List<ScanOutcome>> ScanAsync(IEnumerable<int> computerIds, Action<ScanOutcome>? onCompleted = null, CancellationToken ct = default)
    {
        var outcomes = new List<ScanOutcome>();
        await Parallel.ForEachAsync(computerIds, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelScans, CancellationToken = ct },
            async (id, token) =>
            {
                var outcome = await ScanAsync(id, token);
                lock (outcomes)
                    outcomes.Add(outcome);
                onCompleted?.Invoke(outcome);
            });
        return outcomes;
    }
}
