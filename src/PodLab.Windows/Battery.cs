namespace PodLab.Windows;

// Format cross-checked against Earshot's public Apple proximity advertisement implementation.
internal sealed record Battery(string Model, int? Left, int? Right, int? Case, int? Overall = null)
{
    public const ushort Apple = 0x004C;
    public static Battery? Parse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 9 || packet[0] != 7 || packet[1] < 9) return null;
        var model = (packet[3] << 8) | packet[4];
        var name = model switch {
            0x0220 => "AirPods", 0x0F20 => "AirPods 2", 0x1320 => "AirPods 3",
            0x1920 => "AirPods 4", 0x1B20 => "AirPods 4 ANC", 0x0E20 => "AirPods Pro",
            0x1420 => "AirPods Pro 2", 0x2420 => "AirPods Pro 2 USB-C", 0x2720 => "AirPods Pro 3",
            0x0A20 => "AirPods Max", 0x1F20 => "AirPods Max USB-C", _ => null
        };
        if (name is null) return null;
        var reverse = (packet[5] & 0x20) == 0;
        var low = Level(packet[6] & 15);
        var high = Level(packet[6] >> 4);
        var shell = Level(packet[7] & 15);
        if (model is 0x0A20 or 0x1F20)
            return new(name, null, null, null, low ?? high);
        return new(name, reverse ? high : low, reverse ? low : high, shell);
    }
    private static int? Level(int value) => value <= 10 ? value * 10 : null;
}
