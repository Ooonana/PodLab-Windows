using System.IO.Pipes;
using System.Text.Json;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using WPods.Core;

namespace PodLab.Windows;

internal sealed record PairedPod(string Name, ulong Address, bool Connected)
{
    public override string ToString() => Name;
}

internal sealed record PodReading(Battery? Battery, string Status);

internal static class ConnectedPods
{
    private const string AddressKey = "System.Devices.Aep.DeviceAddress";
    private const string ConnectedKey = "System.Devices.Aep.IsConnected";
    private const int MaxFrame = 1700;

    public static async Task<IReadOnlyList<PairedPod>> ListAsync(CancellationToken token)
    {
        var devices = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            [AddressKey, ConnectedKey], DeviceInformationKind.AssociationEndpoint).AsTask(token);
        var results = new Dictionary<ulong, PairedPod>();
        foreach (var info in devices)
        {
            token.ThrowIfCancellationRequested();
            if (!info.Pairing.IsPaired) continue;
            bool haveAddress = Mac.TryParse(info.Properties.TryGetValue(AddressKey, out var raw) && raw is string s ? s : "", out ulong address);
            object? connection = info.Properties.TryGetValue(ConnectedKey, out var live) ? live : null;
            bool connected = connection is true;
            string name = info.Name;
            if (!haveAddress || connection is not bool)
            {
                try
                {
                    using var device = await BluetoothDevice.FromIdAsync(info.Id).AsTask(token);
                    if (device is null || !device.DeviceInformation.Pairing.IsPaired) continue;
                    address = device.BluetoothAddress;
                    connected = device.ConnectionStatus == BluetoothConnectionStatus.Connected;
                    if (!string.IsNullOrWhiteSpace(device.Name)) name = device.Name;
                }
                catch (Exception error) when (error is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                {
                    continue;
                }
            }
            if (address is 0 or 0xFFFFFFFFFFFF) continue;
            if (!results.TryGetValue(address, out var previous) || (!previous.Connected && connected))
                results[address] = new(name, address, connected);
        }
        return results.Values.OrderByDescending(x => x.Connected).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static Task<PodReading> QueryAsync(PairedPod pod, string? noiseMode, CancellationToken token)
        => Task.Run(() => QueryCoreAsync(pod, noiseMode, token), token);

    private static async Task<PodReading> QueryCoreAsync(PairedPod pod, string? noiseMode, CancellationToken token)
    {
        ListeningMode? target = noiseMode switch
        {
            null => null,
            "off" => ListeningMode.Off,
            "anc" => ListeningMode.NoiseCancellation,
            "transparency" => ListeningMode.Transparency,
            "adaptive" => ListeningMode.Adaptive,
            _ => throw new ArgumentOutOfRangeException(nameof(noiseMode))
        };
        if (!pod.Connected) return new(null, "Connect your AirPods to Windows first.");
        string? unavailable = await ServiceProblemAsync(token);
        if (unavailable is not null) return new(null, unavailable);
        using var pipe = ServicePipes.OpenAap(pod.Address, out int error);
        token.ThrowIfCancellationRequested();
        if (pipe is null) return new(null, OpenError(error));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var state = new DeviceState(DeviceCapabilities.None, DeviceCapabilities.None, new PodSettings());
        byte[] message = new byte[MaxFrame];
        bool sent = false, confirmed = false;
        try
        {
            await pipe.WriteAsync(Aap.Handshake, deadline.Token);
            await ReadUntilAsync(pipe, message, (bytes, count) => ApplyReading(bytes, count, state), deadline.Token);
            await Task.Delay(100, deadline.Token);
            await pipe.WriteAsync(Aap.FeatureFlags, deadline.Token);
            // WPods uses this notification filter for battery and listening-mode reports. Match
            // its saved per-pair ear-detection preference instead of writing another setting.
            await pipe.WriteAsync(Aap.RequestNotifications(ReadEarDetectionPreference(pod.Address)), deadline.Token);

            using var firstReport = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            firstReport.CancelAfter(TimeSpan.FromMilliseconds(2200));
            try
            {
                await ReadUntilAsync(pipe, message, (bytes, count) =>
                {
                    ApplyReading(bytes, count, state);
                    return ConnectedReading.ToBattery(pod.Name, state) is not null;
                }, firstReport.Token);
            }
            catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }

            if (target is { } mode)
            {
                await pipe.WriteAsync(Aap.Setting(Aap.ListeningModeId, (byte)mode), deadline.Token);
                sent = true;
                using var acknowledgement = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                acknowledgement.CancelAfter(TimeSpan.FromMilliseconds(2500));
                try
                {
                    await ReadUntilAsync(pipe, message, (bytes, count) =>
                    {
                        ApplyReading(bytes, count, state);
                        return ConnectedReading.IsModeReport(bytes.AsSpan(1, count - 1), mode);
                    }, acknowledgement.Token);
                    confirmed = true;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (IOException) { }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(ConnectedReading.ToBattery(pod.Name, state), sent ? "Noise command sent, but AirPods didn’t confirm it." : "AirPods did not answer the WPods control channel.");
        }
        catch (IOException ex)
        {
            return new(ConnectedReading.ToBattery(pod.Name, state), ex.Message);
        }
        var battery = ConnectedReading.ToBattery(pod.Name, state);
        return new(battery, confirmed ? "AirPods confirmed the noise mode."
            : sent ? "Noise command sent, but AirPods didn’t confirm it."
            : battery is not null ? "Battery reported by your connected AirPods." : "AirPods did not report battery. Open the case with a bud inside and try again.");
    }

    private static async Task<string?> ServiceProblemAsync(CancellationToken token)
    {
        using var pipe = ServicePipes.Connect(ServicePipes.ServicePipe, out int error);
        token.ThrowIfCancellationRequested();
        if (pipe is null) return error is 2 or 3
            ? "The WPods service isn't running. This build needs the official WPods backend on a compatible Bluetooth adapter."
            : $"Can’t verify the WPods service (Windows error {error}). Open WPods and check its status.";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        var bytes = new byte[8192];
        try
        {
            int length = await ReadFrameAsync(pipe, bytes, limit.Token);
            return length < 2 || bytes[0] != ServicePipes.ServiceStateMessage
                ? "WPods did not return a recognized service status."
                : bytes[1] switch
                {
                    1 => null,
                    0 => "WPods is still starting.",
                    2 => "WPods returned Bluetooth to Windows. Check its adapter status.",
                    3 => "WPods could not use the Bluetooth adapter. Open WPods for details.",
                    4 => "WPods is updating. Try again when it finishes.",
                    _ => "This WPods service version reported an unknown status."
                };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return "WPods did not report its service status.";
        }
        catch (IOException)
        {
            return "The WPods service closed its status connection.";
        }
    }

    private static string OpenError(int code) => code switch
    {
        170 => "Another app already controls this pair. Exit the WPods tray app (not its service), then retry.",
        1167 => "WPods doesn’t see a connected AirPods link. Check they're connected to Windows.",
        1225 or 121 => "AirPods did not open the WPods control channel.",
        _ => $"WPods could not open the AirPods control channel (Windows error {code})."
    };

    private static bool ApplyReading(byte[] frame, int count, DeviceState state)
    {
        ConnectedReading.ApplyPacket(frame.AsSpan(1, count - 1), state);
        return true;
    }

    private static bool ReadEarDetectionPreference(ulong address)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WPods", "settings.json");
            using var stream = File.OpenRead(path);
            if (stream.Length > 512 * 1024) return true;
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("earDetection", out var map)
                && map.ValueKind == JsonValueKind.Object && map.TryGetProperty(Mac.Format(address), out var configured)
                && configured.ValueKind == JsonValueKind.False)
                return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return true;  // WPods' default when the host has no saved preference.
    }

    private static async Task ReadUntilAsync(NamedPipeClientStream pipe, byte[] buffer, Func<byte[], int, bool> accept, CancellationToken token)
    {
        while (true)
        {
            int count = await ReadFrameAsync(pipe, buffer, token);
            if (count == 0 || buffer[0] == ServicePipes.AapEnded) throw new IOException("The AirPods control channel closed.");
            if (count > 1 && buffer[0] == ServicePipes.AapPacket && accept(buffer, count)) return;
        }
    }

    private static async Task<int> ReadFrameAsync(NamedPipeClientStream pipe, byte[] buffer, CancellationToken token)
    {
        int total = 0;
        do
        {
            if (total == buffer.Length) throw new IOException("Unexpectedly large WPods message.");
            int count = await pipe.ReadAsync(buffer.AsMemory(total), token);
            if (count == 0) return 0;
            total += count;
        } while (!pipe.IsMessageComplete);
        return total;
    }
}
