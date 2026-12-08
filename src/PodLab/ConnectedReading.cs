using WPods.Core;

namespace PodLab.Windows;

internal static class ConnectedReading
{
    internal static bool IsModeReport(ReadOnlySpan<byte> packet, ListeningMode mode) =>
        Aap.IsSetting(packet) && packet[6] == Aap.ListeningModeId && packet[7] == (byte)mode;

    internal static void ApplyPacket(ReadOnlySpan<byte> packet, DeviceState state)
    {
        if (packet.Length >= 7 && packet[0] == 4 && packet[1] == 0 && packet[2] == 4 && packet[3] == 0 && packet[5] == 0
            && ((packet[4] == 4 && packet.Length >= 7 + 5 * packet[6]) ||
                (packet[4] == 9 && packet.Length >= 8 && packet[6] == Aap.ListeningModeId)))
            Aap.Apply(packet, state);
    }

    internal static Battery? ToBattery(string name, DeviceState state) =>
        state.HeadphoneBattery.Percent is byte headset ? new Battery(name, null, null, null, headset)
        : state.LeftBattery.Percent is null && state.RightBattery.Percent is null && state.CaseBattery.Percent is null ? null
        : new Battery(name, state.LeftBattery.Percent, state.RightBattery.Percent, state.CaseBattery.Percent);

}
