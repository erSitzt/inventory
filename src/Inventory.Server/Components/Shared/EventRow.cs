using Inventory.Contracts;

namespace Inventory.Server.Components.Shared;

/// <summary>Ein Ereignis in der <see cref="EventTable"/>. Rechner, Abstand zum Start und Schritt gibt es nur in der Ansicht eines Deployments.</summary>
/// <param name="Key">Eindeutig innerhalb der Tabelle; merkt sich, welche Zeile aufgeklappt ist.</param>
/// <param name="SinceStart">Sekunden seit dem Start der Installation auf diesem Rechner, nach dessen Uhr.</param>
public sealed record EventRow(int Key, EventEntry Entry, string? Computer = null, double? SinceStart = null, string? Step = null);
