using System.Net;
using Inventory.Contracts;
using Inventory.Core.Model;

namespace Inventory.Core.Abstractions;

/// <param name="Credential">null = mit der Identität des Server-Prozesses zugreifen.</param>
/// <param name="Accounts">
/// Weitere Zugangsdaten, als die einzelne Schritte laufen (<see cref="StepRunAs.CredentialsUser"/> mit <see cref="JobStep.CredentialId"/>);
/// nur die, nach denen der Job fragen darf.
/// </param>
public sealed record RemoteTarget(string Host, NetworkCredential? Credential, IReadOnlyDictionary<int, NetworkCredential>? Accounts = null)
{
    /// <summary>Das Konto, als das ein Schritt mit <see cref="StepRunAs.CredentialsUser"/> läuft: seine Zugangsdaten, sonst die der Verbindung.</summary>
    public NetworkCredential? RunAsAccount(int? credentialId) => credentialId is { } id ? Accounts?.GetValueOrDefault(id) : Credential;
}

/// <summary>Datei, die mit dem Job auf den Zielrechner kopiert wird.</summary>
/// <param name="RelativePath">Pfad unterhalb des Ordners <see cref="JobFiles.FilesFolder"/> im Job-Verzeichnis.</param>
public sealed record JobFile(string LocalPath, string RelativePath);

/// <summary>Fehler beim Zustellen oder Starten eines Jobs (im Gegensatz zu fehlgeschlagenen Schritten).</summary>
/// <param name="resultMayFollow">
/// Der Job lief womöglich weiter (Agent während des Jobs nicht mehr erreichbar): ein nachgeliefertes Ergebnis darf den
/// Fehlschlag noch ersetzen.
/// </param>
/// <param name="noFallback">Der Rechner selbst ist ungeeignet (etwa ein zu altes .NET Framework): ein anderer Transport scheitert genauso.</param>
/// <param name="failure">Woran es lag, soweit der Transport das weiß; daraus wird die Ursache, die die Oberfläche nennt.</param>
public sealed class RemoteException(string message, Exception? inner = null, bool resultMayFollow = false, bool noFallback = false,
    DeliveryFailure failure = DeliveryFailure.Other) : Exception(message, inner)
{
    public bool ResultMayFollow { get; } = resultMayFollow;
    public bool NoFallback { get; } = noFallback;
    public DeliveryFailure Failure { get; } = failure;
}

/// <summary>Bringt einen Job auf den Zielrechner, lässt ihn dort vom Runner ausführen und holt das Ergebnis.</summary>
public interface IRemoteTransport
{
    TransportKind Kind { get; }

    /// <exception cref="RemoteException">Der Job konnte nicht zugestellt oder gestartet werden.</exception>
    Task<JobResult> RunAsync(RemoteTarget target, JobManifest job, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, CancellationToken ct);
}
