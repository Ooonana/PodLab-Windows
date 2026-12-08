using PodLab.Windows;
var count = 0;
void Check(bool result, string label) { if (!result) throw new Exception(label); count++; }
var p = Convert.FromHexString("071901272020A89F00");
Check(Battery.Parse(p) is { Model: "AirPods Pro 3", Left: 80, Right: 100, Case: null }, "decode Pro 3");
p[5] = 0;
Check(Battery.Parse(p) is { Left: 100, Right: 80 }, "reversed buds");
p[7] = 0x60;
Check(Battery.Parse(p)?.Case == 0, "valid zero case");
Check(Battery.Parse(p.AsSpan(0, 8)) is null, "truncated");
p[3] = 0xFF;
Check(Battery.Parse(p) is null, "unknown model");
var address = "AA:BB:CC:DD:EE:FF";
Check(new Bridge("WSL", "Debian-12", address).Valid, "valid WSL");
Check(new Bridge("SSH", "ryan@linux.local", address).Valid, "valid SSH");
foreach (var input in new[] { "u@host;touch", "-F@host", "u@host\n", "host", "u@host -o" })
    Check(!new Bridge("SSH", input, address).Valid, "rejected unsafe SSH target");
Check(!new Bridge("WSL", "Debian --user root", address).Valid, "rejected WSL args");
Check(!new Bridge("WSL", "Debian", "AA:BB:CC:DD:EE:FF;").Valid, "rejected address");
Check(Bridge.IsMode("anc") && !Bridge.IsMode("restart"), "allowlisted mode");
Console.WriteLine($"{count} assertions passed");
