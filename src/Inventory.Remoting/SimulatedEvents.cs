using Inventory.Contracts;

namespace Inventory.Remoting;

/// <summary>Glaubwürdige Ereignisse für die Simulation, über den abgefragten Zeitraum verteilt und wie beim Runner gefiltert.</summary>
public static class SimulatedEvents
{
    private sealed record Sample(string Log, EventLevel Level, string Source, int Id, string Message);

    private static readonly Sample[] Samples =
    [
        new("Application", EventLevel.Information, "MsiInstaller", 1040, "Beginning a Windows Installer transaction: C:\\Windows\\Inventory\\Jobs\\files\\Setup.msi. Client Process Id: 5120."),
        new("Application", EventLevel.Warning, "Microsoft-Windows-RestartManager", 10010, "Application 'C:\\Program Files\\Example\\Example.exe' (pid 7412) cannot be restarted - Application SID does not match Conductor SID."),
        new("Application", EventLevel.Error, "MsiInstaller", 1015, "Failed to connect to server. Error: 0x80070005"),
        new("Application", EventLevel.Error, "MsiInstaller", 11603, "Product: Example Client -- Error 1603. A fatal error occurred during installation."),
        new("Application", EventLevel.Information, "MsiInstaller", 11707, "Product: Example Client -- Installation completed successfully."),
        new("Application", EventLevel.Information, "MsiInstaller", 1033, "Windows Installer installed the product. Product Name: Example Client. Product Version: 7.5.2.609. Product Language: 1031. Manufacturer: Example Corp. Installation success or error status: 0."),
        new("Application", EventLevel.Error, "Application Error", 1000, "Faulting application name: example.exe, version: 7.5.2.609\nFaulting module name: ucrtbase.dll, version: 10.0.26100.4652\nException code: 0xc0000409"),
        new("Application", EventLevel.Warning, "Microsoft-Windows-User Profiles Service", 1530, "Windows detected your registry file is still in use by other applications or services. The file will be unloaded now."),
        new("System", EventLevel.Error, "Service Control Manager", 7000, "The Example Update Service service failed to start due to the following error:\nThe system cannot find the file specified."),
        new("System", EventLevel.Warning, "Microsoft-Windows-DistributedCOM", 10016, "The application-specific permission settings do not grant Local Activation permission for the COM Server application with CLSID {2593F8B9-4EAF-457C-B68A-50F6B8EA6B54} to the user NT AUTHORITY\\SYSTEM."),
        new("System", EventLevel.Error, "Microsoft-Windows-DistributedCOM", 10010, "The server {1B1F472E-3221-4826-97DB-2C2324D389AE} did not register with DCOM within the required timeout."),
        new("System", EventLevel.Warning, "Microsoft-Windows-Time-Service", 129, "NtpClient was unable to set a domain peer to use as a time source because of discovery error."),
        new("System", EventLevel.Information, "Service Control Manager", 7036, "The Inventory Runner service entered the running state."),
        new("System", EventLevel.Critical, "Microsoft-Windows-Kernel-Power", 41, "The system has rebooted without cleanly shutting down first."),
        new("Setup", EventLevel.Information, "Microsoft-Windows-Servicing", 2, "Package KB5048667 was successfully changed to the Installed state."),
    ];

    public static EventLogData Create(EventQuery query, string host, DateTime nowUtc)
    {
        var to = query.ToUtc is { } end && end < nowUtc ? end : nowUtc;
        var from = query.FromUtc ?? to.AddHours(-24);
        var logs = EventQueries.LogsOf(query);
        var data = new EventLogData();
        foreach (var log in logs.Where(l => !Samples.Any(s => string.Equals(s.Log, l, StringComparison.OrdinalIgnoreCase))))
            data.Warnings.Add($"{log}: Dieses Protokoll gibt es auf dem Rechner nicht.");
        if (to <= from)
            return data;
        // Je Rechner eine feste Verteilung: dieselbe Abfrage zeigt dasselbe Bild.
        var random = new Random(host.ToUpperInvariant().Aggregate(17, (h, c) => unchecked(h * 31 + c)) ^ (int)(from.Ticks / TimeSpan.TicksPerMinute));
        var span = (to - from).TotalSeconds;
        var entries = new List<EventEntry>();
        for (var i = 0; i < 60; i++)
        {
            var sample = Samples[random.Next(Samples.Length)];
            var entry = new EventEntry
            {
                Log = sample.Log, Level = sample.Level, Source = sample.Source, EventId = sample.Id, Message = sample.Message,
                TimeUtc = from.AddSeconds(random.NextDouble() * span), RecordId = 48000 + i,
            };
            if (logs.Any(l => string.Equals(l, entry.Log, StringComparison.OrdinalIgnoreCase))
                && (query.Levels.Count == 0 || query.Levels.Contains(entry.Level))
                && (query.Sources.Count == 0 || query.Sources.Any(s => string.Equals(s, entry.Source, StringComparison.OrdinalIgnoreCase)))
                && (query.EventIds.Count == 0 || query.EventIds.Contains(entry.EventId))
                && EventQueries.TextMatches(entry, query.Text))
                entries.Add(entry);
        }
        var max = EventQueries.Limit(query.MaxEvents);
        data.Truncated = entries.Count > max;
        data.Entries = [.. entries.OrderByDescending(e => e.TimeUtc).Take(max)];
        return data;
    }
}
