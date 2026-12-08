using System.Runtime.InteropServices;

namespace PodLab.Windows;

/// <summary>Read a battery value Windows already has. Does not start an HFP session or pair a device.</summary>
internal static class WindowsBattery
{
    private const uint PresentByEnumerator = 0x101;
    private const uint DevpropByte = 0x03;

    public static Battery[] Read(IReadOnlyList<PairedPod> pods, CancellationToken token)
    {
        var connected = pods.Where(p => p.Connected && p.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (connected.Length == 0) return [];
        // Windows does not expose this property on every adapter/profile. Treat it as optional.
        if (CM_Get_Device_ID_List_SizeW(out uint length, "BTHENUM", PresentByEnumerator) != 0 || length is < 2 or > 262144)
            return [];
        var buffer = new char[(int)length];
        if (CM_Get_Device_ID_ListW("BTHENUM", buffer, length, PresentByEnumerator) != 0) return [];
        var ids = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var results = new List<Battery>(connected.Length);
        foreach (var pod in connected) {
            token.ThrowIfCancellationRequested();
            var compact = pod.Address.Replace(":", "");
            foreach (var id in ids.Where(id => NodeMatchesAddress(id, compact))) {
                if (CM_Locate_DevNodeW(out uint node, id, 0) != 0) continue;
                var key = new PropertyKey { Format = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 };
                uint size = 1;
                if (CM_Get_DevNode_PropertyW(node, ref key, out uint type, out byte level, ref size, 0) != 0
                    || type != DevpropByte || size != 1 || level > 100) continue;
                results.Add(new(pod.Name, null, null, null, level));
                break;
            }
        }
        return results.ToArray();
    }

    internal static bool NodeMatchesAddress(string id, string compact)
    {
        if (!id.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) || compact.Length != 12 || !compact.All(Uri.IsHexDigit))
            return false;
        return id.Split('\\', '&', '_').Any(part => part.Equals(compact, StringComparison.OrdinalIgnoreCase));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey property, out uint type, out byte buffer, ref uint size, uint flags);
}
