using System.Buffers.Binary;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;

namespace PodLab.Windows;

internal static class WPodsNoise
{
    internal static bool TryAddress(string value, out ulong address)
    {
        address = 0;
        return value.Length == 17 && value.Where((c, i) => i % 3 == 2 ? c != ':' : !Uri.IsHexDigit(c)).Count() == 0
            && ulong.TryParse(value.Replace(":", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)
            && address != 0 && address != 0xFFFFFFFFFFFF;
    }

    internal static byte[] OpenFrame(ulong address)
    {
        byte[] open = [(byte)'A', (byte)'P', 0, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt64LittleEndian(open.AsSpan(2), address);
        return open;
    }

    internal static byte[] ModeFrame(string mode) => [4, 0, 4, 0, 9, 0, 13, mode switch {
        "off" => 1, "anc" => 2, "transparency" => 3, "adaptive" => 4,
        _ => throw new ArgumentException("Unknown noise mode.") }, 0, 0, 0];

    internal static string? OpenError(int code) => code switch {
        0 => null,
        170 => "WPods already has a control session for these AirPods. Exit the WPods tray app (not its service) and try again.",
        1167 => "Connect the paired AirPods to Windows first.",
        121 or 1225 => "AirPods did not open the WPods control channel.",
        _ => $"WPods could not open the control channel (Windows error {code})."
    };

    internal static string? StatusError(byte state) => state switch {
        1 => null,
        0 => "WPods is still starting. Wait for it to report ready.",
        2 => "WPods returned the Bluetooth adapter to Windows. Check the adapter status in WPods.",
        3 => "WPods cannot use this Bluetooth adapter. Open WPods for the reason.",
        4 => "WPods is updating. Try again after the update.",
        _ => "Unknown WPods service state. Check the version and status in WPods."
    };

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static async Task RequireReadyAsync(CancellationToken token)
    {
        using var pipe = new NamedPipeClientStream(".", "WPods.Service", PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try {
            await pipe.ConnectAsync(1100, limit.Token);
            pipe.ReadMode = PipeTransmissionMode.Message;
            var msg = new byte[8192];
            int size = await ReadMessage(pipe, msg, limit.Token);
            if (size < 2 || msg[0] != 0x20) throw new IOException("WPods did not return a recognizable service status.");
            if (StatusError(msg[1]) is { } error) throw new IOException(error);
        } catch (TimeoutException) {
            throw new IOException("WPods service is not running. PodLab does not install it or change Bluetooth drivers.");
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            throw new TimeoutException("WPods did not report its Bluetooth status.");
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static async Task<string> SendAsync(ulong address, string mode, CancellationToken token)
    {
        byte[] request = ModeFrame(mode);
        using var pipe = new NamedPipeClientStream(".", "WPods.Aap", PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(13));
        try {
            try { await pipe.ConnectAsync(900, timeout.Token); }
            catch (TimeoutException) { throw new IOException("The WPods service is not available. PodLab does not install or start it."); }
            pipe.ReadMode = PipeTransmissionMode.Message;
            await pipe.WriteAsync(OpenFrame(address), timeout.Token);
            var message = new byte[1700];
            if (await ReadMessage(pipe, message, timeout.Token) != 5 || message[0] != 2)
                throw new IOException("Unrecognized WPods service response.");
            if (OpenError(BinaryPrimitives.ReadInt32LittleEndian(message.AsSpan(1, 4))) is { } error)
                throw new IOException(error);

            // Do not run WPods' full setup sequence: it changes unrelated device settings and requests keys.
            await pipe.WriteAsync(Convert.FromHexString("00000400010002000000000000000000"), timeout.Token);
            while (true) {
                int length = await ReadMessage(pipe, message, timeout.Token);
                if (length >= 5 && message[0] == 0) break;
                if (length == 0 || message[0] == 1)
                    throw new IOException("The AirPods control channel closed before handshake.");
            }
            await Task.Delay(100, timeout.Token);
            // Advertise standard AAP feature support like WPods does; don't change ear detection or request keys.
            await pipe.WriteAsync(Convert.FromHexString("040004004D00FF00000000000000"), timeout.Token);
            await pipe.WriteAsync(request, timeout.Token);
            using var confirm = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            confirm.CancelAfter(TimeSpan.FromMilliseconds(1500));
            try {
                while (true) {
                    int length = await ReadMessage(pipe, message, confirm.Token);
                    if (length == 0 || message[0] == 1) break;
                    if (length >= 12 && message[0] == 0 && message.AsSpan(1, 11).SequenceEqual(request))
                        return "AirPods reported the requested mode.";
                }
            } catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            return "Command sent through WPods; AirPods didn’t confirm it.";
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            throw new TimeoutException("WPods noise control timed out.");
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task<int> ReadMessage(NamedPipeClientStream pipe, byte[] buffer, CancellationToken token)
    {
        int offset = 0;
        do {
            if (offset == buffer.Length) throw new IOException("WPods service message is too large.");
            int count = await pipe.ReadAsync(buffer.AsMemory(offset), token);
            if (count == 0) return 0;
            offset += count;
        } while (!pipe.IsMessageComplete);
        return offset;
    }
}
