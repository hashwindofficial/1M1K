using System.Runtime.InteropServices;

sealed class Input
{
    [StructLayout(LayoutKind.Sequential)] struct Device { public ushort page, usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public uint kind, size; public IntPtr device, param; }
    [StructLayout(LayoutKind.Sequential)] struct Native { public uint kind; public Body body; }
    [StructLayout(LayoutKind.Explicit)]
    struct Body
    {
        [FieldOffset(0)] public int x;
        [FieldOffset(4)] public int y;
        [FieldOffset(8)] public int wheel;
        [FieldOffset(12)] public uint mouseFlags;
        [FieldOffset(2)] public ushort scan;
        [FieldOffset(4)] public uint keyFlags;
        [FieldOffset(16)] public IntPtr keyExtra;
        [FieldOffset(24)] public IntPtr mouseExtra;
    }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Device[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, [Out] byte[] buf, ref uint size, uint header);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, Native[] input, int size);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    public static bool Capture(IntPtr hwnd, bool active)
    {
        var devices = new Device[2];
        for (ushort i = 0; i < 2; i++) devices[i] = new Device { page = 1, usage = (ushort)(i == 0 ? 2 : 6), flags = active ? 48u : 1u, target = active ? hwnd : IntPtr.Zero };
        return RegisterRawInputDevices(devices, 2, (uint)Marshal.SizeOf<Device>());
    }
    public static byte[] Packet(byte kind, int a, int b)
    {
        var msg = new byte[9]; msg[0] = kind; BitConverter.TryWriteBytes(msg.AsSpan(1), a); BitConverter.TryWriteBytes(msg.AsSpan(5), b); return msg;
    }
    readonly byte[] buf = new byte[128];
    bool alt;
    public void Read(IntPtr handle, Action<byte[]> send, Action exit)
    {
        int offset = Marshal.SizeOf<Header>(); uint size = (uint)buf.Length;
        uint count = GetRawInputData(handle, 0x10000003, buf, ref size, (uint)offset);
        if (count == uint.MaxValue || count < offset + 16 || BitConverter.ToInt64(buf, 8) == 0) return;
        var data = buf.AsSpan(offset);
        if (BitConverter.ToUInt32(buf) == 1)
        {
            int key = BitConverter.ToUInt16(data), flags = BitConverter.ToUInt16(data[2..]);
            if (key == 0 || key >= 255 || flags > 3) return;
            if (key == 56) alt = (flags & 1) == 0;
            if (key == 1 || alt && key == 45) { exit(); return; }
            send(Packet(1, key, flags));
        }
        else if (BitConverter.ToUInt32(buf) == 0 && count >= offset + 24)
        {
            if ((BitConverter.ToUInt16(data) & 1) == 0)
            {
                int x = BitConverter.ToInt32(data[12..]), y = BitConverter.ToInt32(data[16..]);
                if (x != 0 || y != 0) send(Packet(2, x, y));
            }
            int buttons = BitConverter.ToUInt16(data[4..]);
            for (int i = 0; i < 10; i++) if ((buttons & (1 << i)) != 0) send(Packet(3, i / 2, i % 2));
            if ((buttons & 3072) != 0) send(Packet(4, BitConverter.ToInt16(data[6..]), (buttons & 2048) != 0 ? 1 : 0));
        }
    }
    readonly HashSet<(byte kind, int id, int flags)> held = new();
    public void Apply(byte[] msg)
    {
        byte k = msg[0]; int a = BitConverter.ToInt32(msg, 1), b = BitConverter.ToInt32(msg, 5);
        var n = new Native();
        switch (k)
        {
            case 1 when a is > 0 and < 255 && b is >= 0 and <= 3:
                n.kind = 1; n.body.scan = (ushort)a; n.body.keyFlags = (uint)(8 | (b >> 1) | ((b & 1) << 1)); break;
            case 2 when a is >= -65535 and <= 65535 && b is >= -65535 and <= 65535:
                n.body.x = a; n.body.y = b; n.body.mouseFlags = 1; break;
            case 3 when a is >= 0 and <= 4 && b is 0 or 1:
                n.body.mouseFlags = (uint)(2 << (2 * Math.Min(3, a) + b)); if (a >= 3) n.body.wheel = a - 2; break;
            case 4 when a is >= -32768 and <= 32767 && b is 0 or 1:
                n.body.mouseFlags = (uint)(2048 << b); n.body.wheel = a; break;
            default: throw new IOException("Unsupported input event.");
        }
        if (SendInput(1, new[] { n }, Marshal.SizeOf<Native>()) != 1) throw new IOException("Windows blocked input.");
        if (k is 1 or 3)
        {
            if ((b & 1) == 0) held.Add((k, a, b)); else held.Remove((k, a, b & ~1));
        }
    }
    public void Release()
    {
        alt = false;
        foreach (var e in held.ToArray()) try { Apply(Packet(e.kind, e.id, e.flags | 1)); } catch (IOException) { }
        held.Clear();
    }
}
