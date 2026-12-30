using Inventory.Core;
using Inventory.Core.Model;

namespace Inventory.Data.Services;

/// <summary>Zu welchem Gerät ein Foto gehören könnte.</summary>
/// <param name="Reason">Woran es erkannt wurde.</param>
/// <param name="Value">Der Wert, wie er auf dem Foto steht.</param>
public sealed record PhotoSuggestion(PhotoTargetChoice Choice, PhotoField Reason, string Value);

/// <summary>
/// Sucht zu Abgelesenem das passende Gerät. Einmal aufgebaut, gilt es für alle Fotos eines Rundgangs: Verglichen wird über
/// Nachschlagen, nicht Gerät für Gerät.
/// </summary>
public sealed class PhotoTargetIndex
{
    /// <summary>Kürzere Nummern stehen zufällig auch auf anderen Geräten.</summary>
    private const int MinCode = 4;

    private readonly Dictionary<(PhotoField, string), HashSet<PhotoTarget>> _targets = [];
    private readonly Dictionary<PhotoTarget, PhotoTargetChoice> _choices = [];

    public PhotoTargetIndex(IEnumerable<Computer> computers, IEnumerable<NetworkDevice> devices, DateTime now)
    {
        foreach (var computer in computers)
        {
            var target = PhotoTarget.Computer(computer.Id);
            _choices[target] = new(target, computer.Name, computer.Model);
            Add(target, PhotoField.SerialNumber, Code(computer.SerialNumber));
            Add(target, PhotoField.InventoryNumber, Code(computer.InventoryNumber));
            foreach (var mac in PhotoFindings.Macs(computer))
                Add(target, PhotoField.MacAddress, WakeOnLan.NormalizeMac(mac));
            // Eine alte Adresse kann per DHCP längst ein anderer Rechner haben.
            if (!computer.IpOutdated(now))
                Add(target, PhotoField.IpAddress, computer.IpAddress);
            Add(target, PhotoField.Name, PhotoFindings.HostName(computer.Name));
        }
        foreach (var device in devices)
        {
            // Ein Gerät, das ein Rechner der Liste ist, steht dort: Seine Merkmale führen zum Rechner.
            var target = device.ComputerId is { } computer ? PhotoTarget.Computer(computer) : PhotoTarget.Device(device.Id);
            _choices.TryAdd(target, new(target, device.DisplayName, device.IpAddress));
            Add(target, PhotoField.SerialNumber, Code(device.SerialNumber));
            Add(target, PhotoField.InventoryNumber, Code(device.InventoryNumber));
            Add(target, PhotoField.MacAddress, WakeOnLan.NormalizeMac(device.MacAddress));
            foreach (var address in PhotoFindings.Addresses(device))
                Add(target, PhotoField.IpAddress, address);
            Add(target, PhotoField.Name, PhotoFindings.HostName(device.Name));
            Add(target, PhotoField.Name, PhotoFindings.HostName(device.DiscoveredName));
        }
    }

    private static string? Code(string? value) => PhotoFindings.Code(value) is { Length: >= MinCode } code ? code : null;

    private void Add(PhotoTarget target, PhotoField field, string? key)
    {
        if (string.IsNullOrEmpty(key))
            return;
        if (!_targets.TryGetValue((field, key), out var targets))
            _targets[(field, key)] = targets = [];
        targets.Add(target);
    }

    /// <summary>
    /// Je abgelesenem Gerät höchstens ein Vorschlag, nach dem stärksten Merkmal. Passt ein Merkmal auf mehrere Geräte, zählt es
    /// nicht: Lieber kein Vorschlag als ein geratener.
    /// </summary>
    public IReadOnlyList<PhotoSuggestion> Suggest(Photo photo)
    {
        var suggestions = new List<PhotoSuggestion>();
        foreach (var label in PhotoFindings.Reading(photo)?.Devices ?? [])
        {
            if (Find(label) is { } found && suggestions.All(s => s.Choice.Target != found.Choice.Target))
                suggestions.Add(found);
        }
        return suggestions;
    }

    private PhotoSuggestion? Find(PhotoLabel label)
    {
        IEnumerable<(PhotoField Field, string? Key, string? Value)> keys =
        [
            (PhotoField.SerialNumber, Code(label.SerialNumber), label.SerialNumber),
            (PhotoField.InventoryNumber, Code(label.InventoryNumber), label.InventoryNumber),
            .. label.Macs.Select(m => (PhotoField.MacAddress, (string?)m, (string?)m)),
            .. label.Ips.Select(a => (PhotoField.IpAddress, (string?)a, (string?)a)),
            (PhotoField.Name, PhotoFindings.HostName(label.Name), label.Name),
        ];
        foreach (var (field, key, value) in keys)
        {
            if (!string.IsNullOrEmpty(key) && _targets.TryGetValue((field, key), out var targets) && targets.Count == 1)
                return new(_choices[targets.First()], field, value!);
        }
        return null;
    }
}
