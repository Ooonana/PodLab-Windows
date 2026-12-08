namespace PodLab.Windows;

internal sealed record PairedPod(string Name, string Address, bool Connected)
{
    public override string ToString() => Connected ? $"{Name} (connected)" : Name;
}

internal static class PairedSelection
{
    public static PairedPod Select(IReadOnlyList<PairedPod> devices, string? saved)
    {
        if (!string.IsNullOrEmpty(saved)) return devices.FirstOrDefault(x => x.Address.Equals(saved, StringComparison.OrdinalIgnoreCase))
            ?? throw new IOException("The selected device is no longer paired. Choose another device in Settings.");
        var pods = devices.Where(x => x.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)).ToArray();
        return pods.Where(x => x.Connected).ToArray() is [var connected] ? connected
            : pods is [var one] ? one
            : throw new IOException(pods.Length == 0 ? "No paired AirPods found. Pair them in Windows, or choose your renamed device in Settings."
                : "Several AirPods are paired. Choose the pair to control in Settings.");
    }
}
