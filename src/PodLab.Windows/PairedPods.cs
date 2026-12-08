using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace PodLab.Windows;

internal static class PairedPods
{
    private const string AddressKey = "System.Devices.Aep.DeviceAddress";
    private const string ConnectedKey = "System.Devices.Aep.IsConnected";

    public static async Task<IReadOnlyList<PairedPod>> ListAsync(CancellationToken token)
    {
        // Query existing classic Bluetooth associations. No advertisement watcher or discovery scan.
        var devices = await DeviceInformation.FindAllAsync(
            BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            [AddressKey, ConnectedKey], DeviceInformationKind.AssociationEndpoint).AsTask(token);
        var result = new Dictionary<string, PairedPod>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices) {
            token.ThrowIfCancellationRequested();
            if (!device.Pairing.IsPaired) continue;
            string? compact = device.Properties.TryGetValue(AddressKey, out var raw) && raw is string value
                ? value.Replace(":", "").Replace("-", "") : null;
            bool connected = device.Properties.TryGetValue(ConnectedKey, out var live) && live is true;
            string name = device.Name;
            if (compact?.Length != 12 || !compact.All(Uri.IsHexDigit) || live is not bool) {
                try {
                    using var classic = await BluetoothDevice.FromIdAsync(device.Id).AsTask(token);
                    if (classic is null || !classic.DeviceInformation.Pairing.IsPaired) continue;
                    compact = classic.BluetoothAddress.ToString("X12", System.Globalization.CultureInfo.InvariantCulture);
                    connected = classic.ConnectionStatus == BluetoothConnectionStatus.Connected;
                    if (!string.IsNullOrWhiteSpace(classic.Name)) name = classic.Name;
                } catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) {
                    continue;
                }
            }
            var address = string.Join(":", Enumerable.Range(0, 6).Select(i => compact.Substring(i * 2, 2))).ToUpperInvariant();
            if (!WPodsNoise.TryAddress(address, out _)) continue;
            var entry = new PairedPod(name, address, connected);
            if (!result.TryGetValue(address, out var old) || (!old.Connected && connected)) result[address] = entry;
        }
        return result.Values.OrderByDescending(x => x.Connected).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

}
