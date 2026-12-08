namespace PodLab.Windows;

internal sealed record TraySettings(bool Battery = true, bool KeepInTray = true, string NoiseBackend = "None",
    string Target = "", string AirPods = "", bool ShowTrayBattery = false, string? WPodsAirPods = null)
{
    public bool ValidNoise => NoiseBackend switch {
        "WPods" => true,
        "SSH" or "WSL" => new Bridge(NoiseBackend, Target, AirPods).Valid,
        _ => false
    };

    public static TraySettings Migrate(Bridge legacy) => legacy.Valid
        ? new(NoiseBackend: legacy.Transport, Target: legacy.Target, AirPods: legacy.AirPods)
        : new();
}
