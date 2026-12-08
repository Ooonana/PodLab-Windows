using PodLab.Windows;
using WPods.Core;

static void Check(bool good, string message)
{
    if (!good) throw new Exception(message);
}
static DeviceState State() => new(DeviceCapabilities.None, DeviceCapabilities.None, new PodSettings());

var frame = Convert.FromHexString("0400040004000304004F020002005001000800300100");
var earbuds = State();
ConnectedReading.ApplyPacket(frame, earbuds);
Check(ConnectedReading.ToBattery("AirPods", earbuds) is { Left: 79, Right: 80, Case: 48, Overall: null }, "split component decoding");
Check(earbuds.RightBattery.Status == BatteryStatus.Charging, "upstream charging status");
var truncated = State();
ConnectedReading.ApplyPacket(frame.AsSpan(0, frame.Length - 1), truncated);
Check(ConnectedReading.ToBattery("AirPods", truncated) is null, "no partial results from a malformed packet");
var absences = State();
ConnectedReading.ApplyPacket(Convert.FromHexString("040004000400030400FF020002000004000800000100"), absences);
Check(ConnectedReading.ToBattery("AirPods", absences) is { Left: null, Right: null, Case: 0 }, "disconnected and genuine zero percent differ");
var headset = State();
ConnectedReading.ApplyPacket(Convert.FromHexString("040004000400010100630200"), headset);
Check(ConnectedReading.ToBattery("Max", headset) is { Overall: 99, Left: null }, "headset single battery");
var ack = Convert.FromHexString("0400040009000D02000000");
Check(ConnectedReading.IsModeReport(ack, ListeningMode.NoiseCancellation), "matching mode acknowledged");
Check(!ConnectedReading.IsModeReport(ack, ListeningMode.Transparency), "different mode not acknowledged");
ack[6] = 0x0A;
Check(!ConnectedReading.IsModeReport(ack, ListeningMode.NoiseCancellation), "other settings are not acknowledgments");
Console.WriteLine("8 WPods packet assertions passed.");
