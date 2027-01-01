using System;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;


internal sealed class DisplaySession : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct PathInfo
    {
        public long SourceAdapter;
        public uint SourceId, SourceMode, SourceStatus;
        public uint TargetAdapterLow, TargetAdapterHigh, TargetId, TargetMode, Technology, Rotation, Scaling, Numerator, Denominator, ScanLine, Available, TargetStatus, Flags;
    }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    struct Mode { public uint Type; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PathInfo[] path, ref uint modes, [Out] Mode[] mode, IntPtr id);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint count, PathInfo[] path, uint modes, Mode[] mode, uint flags);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] packet);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int index, [In, Out] byte[] data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, byte[] data, IntPtr h, int flags, IntPtr param);
    static void Check(int result)
    {
        if (result != 0) throw new IOException("Windows display error " + result);
    }
    static byte[] Info(PathInfo p, uint type)
    {
        var data = new byte[type == 2 ? 420 : 80];
        uint[] header = { type, (uint)data.Length, p.TargetAdapterLow, p.TargetAdapterHigh, p.TargetId };
        Buffer.BlockCopy(header, 0, data, 0, 20);
        Check(DisplayConfigGetDeviceInfo(data));
        return data;
    }
    static string Name(PathInfo p) => System.Text.Encoding.Unicode.GetString(Info(p, 2), 36, 128).TrimEnd('\0').Trim();
    static (PathInfo[], Mode[]) Read()
    {
        Check(GetDisplayConfigBufferSizes(2, out var n, out var m));
        var paths = new PathInfo[n]; var modes = new Mode[m];
        Check(QueryDisplayConfig(2, ref n, paths, ref m, modes, IntPtr.Zero));
        Array.Resize(ref paths, (int)n); Array.Resize(ref modes, (int)m);
        return (paths, modes);
    }
    readonly PathInfo[] original;
    readonly Mode[] modes;
    readonly PathInfo target;
    readonly int width, height;
    readonly string modelName;
    bool changed;
    public DisplaySession(string model)
    {
        (original, modes) = Read();
        if (original.Length != 2 || original[0].SourceAdapter != original[1].SourceAdapter || original[0].SourceId != original[1].SourceId)
            throw new IOException("Native mode requires two duplicated displays.");
        target = original.Single(p => Name(p).Split(' ').Last().Equals(model, StringComparison.OrdinalIgnoreCase));
        modelName = Name(target);
        var preferred = Info(target, 3);
        width = BitConverter.ToInt32(preferred, 20); height = BitConverter.ToInt32(preferred, 24);
        if (width <= 0 || height <= 0) throw new IOException("No native resolution reported.");
    }
    static byte[] Settings(int index)
    {
        byte[] d = new byte[220]; d[68] = 220;
        return EnumDisplaySettings(null!, index, d) ? d : Array.Empty<byte>();
    }
    static int Width(byte[] d) => BitConverter.ToInt32(d, 172);
    static int Height(byte[] d) => BitConverter.ToInt32(d, 176);
    static int Rate(byte[] d) => BitConverter.ToInt32(d, 184);
    public static string State()
    {
        var d = Settings(-1);
        return string.Join(" + ", Read().Item1.Select(Name)) + " " + Width(d) + "x" + Height(d) + " @ " + Rate(d);
    }
    public void Start()
    {
        // Windows can assign a virtual target ID while mirroring. Recheck the
        // physical model after the topology change before continuing.
        changed = true;
        Check(SetDisplayConfig(0, null!, 0, null!, 0x80 | 8));
        var now = Read().Item1.Single();
        if (Name(now) != modelName || now.TargetAdapterLow != target.TargetAdapterLow || now.TargetAdapterHigh != target.TargetAdapterHigh)
            throw new IOException("Windows selected another display.");
        var current = Settings(-1);
        if (Width(current) == width && Height(current) == height) return;
        BitConverter.GetBytes(0x180000).CopyTo(current, 72);
        BitConverter.GetBytes(width).CopyTo(current, 172);
        BitConverter.GetBytes(height).CopyTo(current, 176);
        Check(ChangeDisplaySettingsEx(null!, current, IntPtr.Zero, 2, IntPtr.Zero));
        Check(ChangeDisplaySettingsEx(null!, current, IntPtr.Zero, 4, IntPtr.Zero));
        current = Settings(-1);
        if (Width(current) != width || Height(current) != height) throw new IOException("Native mode unavailable.");
    }
    public void Dispose()
    {
        if (!changed) return;
        int result = SetDisplayConfig((uint)original.Length, original, (uint)modes.Length, modes, 0x40 | 0x80);
        if (result != 0) result = SetDisplayConfig((uint)original.Length, original, (uint)modes.Length, modes, 0x40 | 0x80 | 0x400);
        if (result != 0) Check(SetDisplayConfig(0, null!, 0, null!, 0x80 | 2));
        changed = false;
    }
}
