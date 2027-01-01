using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
public class MonitorProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Physical { public IntPtr handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string name; }
    delegate bool Callback(IntPtr m, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr r, Callback cb, IntPtr d);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint n);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint n, [Out] Physical[] p);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, Physical[] p);
    [DllImport("dxva2.dll")] static extern bool GetCapabilitiesStringLength(IntPtr h, out uint n);
    [DllImport("dxva2.dll", CharSet = CharSet.Ansi)] static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, System.Text.StringBuilder s, uint n);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, out uint type, out uint value, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte code, uint value);
    public record ScreenInfo(string Model, uint Current, uint[] Sources)
    {
        public override string ToString() => Model + "  ·  Active input: " + Label(Current);
    }
    public static string Label(uint n) => n switch { 15 => "DisplayPort 1", 16 => "DisplayPort 2", 17 => "HDMI 1", 18 => "HDMI 2", 19 => "HDMI 3", _ => $"Source {n:X2}" };
    internal static uint[] Inputs(string caps)
    {
        var raw = Regex.Match(caps, @"(?i)\b60\s*\(([a-f0-9\s]+)\)").Groups[1].Value;
        uint[] ids = Regex.Matches(raw, @"(?i)\b[a-f0-9]{2}\b").Select(x => Convert.ToUInt32(x.Value, 16)).Distinct().ToArray();
        return ids;
    }
    // Keep the original physical monitor handles, never an enumeration index across scans.
    static readonly object gate = new();
    static List<Physical[]> retained = new();
    static Dictionary<string, (IntPtr Handle, uint[] Sources)> displays = new();
    public static void Release()
    {
        lock (gate)
        {
            displays.Clear();
            foreach (var group in retained) DestroyPhysicalMonitors((uint)group.Length, group);
            retained.Clear();
        }
    }
    public static List<ScreenInfo> Scan(string? target = null, uint? expected = null, uint? next = null)
    {
        lock (gate)
        {
            if (target != null && displays.TryGetValue(target, out var cached)
                && GetVCPFeatureAndVCPFeatureReply(cached.Handle, 0x60, out _, out uint current, out _))
            {
                if (next == null || !cached.Sources.Contains(next.Value) || (current != expected && current != next))
                    throw new IOException("Source changed. Rescan before switching.");
                if (current == next || SetVCPFeature(cached.Handle, 0x60, next.Value))
                    return [new ScreenInfo(target, next.Value, cached.Sources)];
            }
            Release();
            return FullScan(target, expected, next);
        }
    }
    static List<ScreenInfo> FullScan(string? target = null, uint? expected = null, uint? next = null)
    {
        var result = new List<ScreenInfo>();
        var handles = new List<IntPtr>();
        var sets = new List<Physical[]>();
        try
        {
            bool ok = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, dc, r, d) =>
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m, out uint n) || n == 0) return true;
                var ps = new Physical[n]; if (!GetPhysicalMonitorsFromHMONITOR(m, n, ps)) return true;
                sets.Add(ps);
                foreach (var p in ps)
                {
                    if (!GetVCPFeatureAndVCPFeatureReply(p.handle, 0x60, out _, out uint v, out _)) continue;
                    if (!GetCapabilitiesStringLength(p.handle, out uint size) || size == 0 || size > 65535) continue;
                    var s = new System.Text.StringBuilder((int)size);
                    if (!CapabilitiesRequestAndCapabilitiesReply(p.handle, s, size)) continue;
                    string caps = s.ToString();
                    string model = Regex.Match(caps, @"(?i)model\(([^)]+)\)").Groups[1].Value.Trim();
                    var ids = Inputs(caps);
                    if (model.Length == 0 || ids.Length < 2 || !ids.Contains(v)) continue;
                    result.Add(new(model, v, ids)); handles.Add(p.handle);
                }
                return true;
            }, IntPtr.Zero);
            if (!ok) throw new IOException("Monitor scan failed.");
            foreach (var item in result)
                if (result.Count(x => x.Model == item.Model) == 1)
                    displays.Add(item.Model, (handles[result.IndexOf(item)], item.Sources));
            retained = sets;
            sets = new();
            if (target != null)
            {
                var matches = result.Where(x => x.Model == target).ToList();
                if (matches.Count != 1) throw new IOException("Select a uniquely identifiable shared display.");
                var item = matches[0];
                if (item.Current == next) return result;
                if (item.Current != expected || next == null || !item.Sources.Contains(next.Value)) throw new IOException("Source changed. Rescan before switching.");
                if (!SetVCPFeature(handles[result.IndexOf(item)], 0x60, next.Value)) throw new IOException("Display declined the input change.");
            }
            return result;
        }
        finally { foreach (var ps in sets) DestroyPhysicalMonitors((uint)ps.Length, ps); }
    }
}
