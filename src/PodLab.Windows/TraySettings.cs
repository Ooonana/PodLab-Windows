namespace PodLab.Windows;

internal sealed record TraySettings(bool Battery = true, bool KeepInTray = true, string NoiseBackend = "None",
    string Target = "", string AirPods = "", bool ShowTrayBattery = false)
{
    public bool ValidNoise => NoiseBackend switch {
        "WPods" => WPodsNoise.TryAddress(AirPods, out _),
        "SSH" or "WSL" => new Bridge(NoiseBackend, Target, AirPods).Valid,
        _ => false
    };

    public static TraySettings Migrate(Bridge legacy) => legacy.Valid
        ? new(NoiseBackend: legacy.Transport, Target: legacy.Target, AirPods: legacy.AirPods)
        : new();
}
