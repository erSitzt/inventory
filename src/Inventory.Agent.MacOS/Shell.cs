using System.Diagnostics;
using System.Text;

namespace Inventory.Agent.MacOS;

/// <summary>Startet Programme des Systems und liest ihre Ausgabe; bricht nach einer Frist ab.</summary>
internal static class Shell
{
    private static readonly object Sync = new();
    /// <summary>
    /// Das laufende Programm je Job: Der Agent arbeitet einen leichten Job neben einem schweren ab, und der Abbruch des einen
    /// beendet nicht das Programm des anderen.
    /// </summary>
    private static readonly Dictionary<object, Process> Current = new();
    private static readonly AsyncLocal<object?> Owner = new();
    private static readonly object NoJob = new();

    /// <summary>Was ab jetzt auf diesem Thread läuft, gehört zu <paramref name="job"/> (<see cref="Kill"/>); null = zu keinem.</summary>
    public static void RunFor(object? job) => Owner.Value = job;

    /// <summary>Ausgabe des Programms; null, wenn es nicht startet, scheitert oder die Frist überschreitet.</summary>
    /// <param name="acceptExitCodes">Exitcodes, bei denen die Ausgabe trotzdem gilt (z. B. 1 bei defaults ohne Eintrag).</param>
    public static string? Run(string file, IEnumerable<string> arguments, TimeSpan? timeout = null, params int[] acceptExitCodes)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        var owner = Owner.Value ?? NoJob;
        try
        {
            using var process = Process.Start(info);
            if (process is null)
                return null;
            lock (Sync)
                Current[owner] = process;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout ?? TimeSpan.FromSeconds(60)))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return null;
            }
            process.WaitForExit();
            _ = error.Result;
            return process.ExitCode == 0 || acceptExitCodes.Contains(process.ExitCode) ? output.Result : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            lock (Sync)
                Current.Remove(owner);
        }
    }

    public static string? Run(string file, params string[] arguments) => Run(file, arguments, null);

    /// <summary>Beendet das Programm, das gerade für den Job läuft (Abbruch des Jobs).</summary>
    public static void Kill(object job)
    {
        Process? process;
        lock (Sync)
            Current.TryGetValue(job, out process);
        try { process?.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
    }
}
