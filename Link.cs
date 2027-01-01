using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using System.Threading.Channels;

record Lan(IPAddress Address, IPAddress Mask)
{
    public override string ToString() => Address.ToString();
    public static bool Private(IPAddress ip)
    {
        var a = ip.GetAddressBytes();
        return a.Length == 4 && (a[0] == 10 || a[0] == 192 && a[1] == 168 || a[0] == 172 && a[1] >= 16 && a[1] <= 31);
    }
    public bool Allows(IPAddress peer) => Private(Address) && Private(peer) && !Address.Equals(peer) &&
    Address.GetAddressBytes().Zip(peer.GetAddressBytes()).Zip(Mask.GetAddressBytes()).All(t =>
    ((t.First.First ^ t.First.Second) & t.Second) == 0);
    public static Lan[] List() => NetworkInterface.GetAllNetworkInterfaces()
    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
    .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => Private(g.Address)))
    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => Private(u.Address) && u.PrefixLength >= 8)
    .Select(u => new Lan(u.Address, u.IPv4Mask)).ToArray();
}

sealed class Link : IDisposable
{

    public static X509Certificate2 Identity(bool persist = true)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=1M1K", key, HashAlgorithmName.SHA256);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddYears(10));
        var blob = cert.Export(X509ContentType.Pfx);
        try { return X509CertificateLoader.LoadPkcs12(blob, (string?)null, persist ? X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet : X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(blob); }
    }
    readonly string? expected;
    bool verified;
    readonly TcpClient tcp;
    readonly SslStream stream;
    sealed record Pending(byte[] Bytes)
    {
        public long Updated = System.Diagnostics.Stopwatch.GetTimestamp();
    }
    readonly Channel<Pending> queue = Channel.CreateBounded<Pending>(256);
    readonly object gate = new();
    Pending? motion;
    static bool Stale(Pending p) => System.Diagnostics.Stopwatch.GetElapsedTime(p.Updated).TotalMilliseconds > 16;
    public Link(TcpClient client, string? secret)
    {
        expected = secret; tcp = client; tcp.NoDelay = true;
        stream = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => cert != null && (expected == null || Pairing.Id(cert) == expected));
    }
    public async Task Authenticate(bool receive, X509Certificate2 self, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(10000);
        if (receive) await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = self,
            ClientCertificateRequired = true,
            ApplicationProtocols = [new SslApplicationProtocol("onebridge-setup")],
            AllowTlsResume = false,
            EnabledSslProtocols = SslProtocols.Tls13
        }, limit.Token);
        else await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "1M1K",
            ClientCertificates = new X509CertificateCollection { self },
            ApplicationProtocols = [new SslApplicationProtocol("onebridge-setup")],
            AllowTlsResume = false,
            EnabledSslProtocols = SslProtocols.Tls13
        }, limit.Token);
        if (!stream.IsMutuallyAuthenticated) throw new AuthenticationException();
    }
    public async Task CheckMonitor(string model, uint altInput, CancellationToken token)
    {
        var expectedMapping = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(model.ToUpperInvariant() + "/" + altInput));
        await stream.WriteAsync(expectedMapping, token);
        var theirs = new byte[expectedMapping.Length]; await stream.ReadExactlyAsync(theirs, token);
        if (!expectedMapping.SequenceEqual(theirs)) throw new IOException("Shared monitor or Alt input differs. Check setup on both PCs.");
    }
    public bool SupportsSetup => stream.NegotiatedApplicationProtocol == new SslApplicationProtocol("onebridge-setup");
    public record Options(Dictionary<string, int> Displays, bool Text, string Model, uint Port);
    public async Task<Options> Exchange(Options local, CancellationToken token)
    {
        if (!verified || !SupportsSetup) throw new AuthenticationException();
        var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(local);
        if (data.Length > 4096) throw new IOException("Display list too large.");
        await stream.WriteAsync(BitConverter.GetBytes(data.Length), token);
        await stream.WriteAsync(data, token);
        var len = new byte[4];
        await stream.ReadExactlyAsync(len, token);
        int n = BitConverter.ToInt32(len);
        if (n is < 1 or > 4096) throw new IOException("Invalid setup.");
        var bytes = new byte[n];
        await stream.ReadExactlyAsync(bytes, token);
        var other = System.Text.Json.JsonSerializer.Deserialize<Options>(bytes);
        if (other?.Displays == null) throw new IOException("Missing display list.");
        return other;
    }
    public void SendText(string value)
    {
        if (!verified || value.Length is 0 or > 8192) return;
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        if (bytes.Length > 8192) return;
        var frame = new byte[9 + 9 * ((bytes.Length + 7) / 8)];
        Input.Packet(6, bytes.Length, 0).CopyTo(frame, 0);
        for (int i = 0; i < bytes.Length; i += 8)
        {
            int offset = 9 + 9 * (i / 8);
            frame[offset] = 7;
            Array.Copy(bytes, i, frame, offset + 1, Math.Min(8, bytes.Length - i));
        }
        lock (gate) { motion = null; queue.Writer.TryWrite(new Pending(frame)); }
    }
    public async Task Confirm(bool allow, CancellationToken token)
    {
        if (!allow) throw new AuthenticationException("Request declined.");
        await stream.WriteAsync(new byte[] { 1 }, token);
        var response = new byte[1]; await stream.ReadExactlyAsync(response, token);
        if (response[0] != 1) throw new AuthenticationException();
        verified = true;
    }
    public async Task<(string Name, string Id, string Digits)> Identify(bool alt, string name, string? known, CancellationToken token)
       => await Pairing.Compare(stream, alt, name, known, token);
    public void Send(byte[] packet)
    {
        lock (gate)
        {
            if (packet[0] == 2 && motion != null)
            {
                var old = motion.Bytes;
                bool stale = Stale(motion);
                int x = BitConverter.ToInt32(packet, 1) + (stale ? 0 : BitConverter.ToInt32(old, 1));
                int y = BitConverter.ToInt32(packet, 5) + (stale ? 0 : BitConverter.ToInt32(old, 5));
                if (x is >= -65535 and <= 65535 && y is >= -65535 and <= 65535)
                {
                    BitConverter.TryWriteBytes(old.AsSpan(1), x);
                    BitConverter.TryWriteBytes(old.AsSpan(5), y);
                    motion.Updated = System.Diagnostics.Stopwatch.GetTimestamp();
                    return;
                }
            }
            var next = new Pending(packet);
            if (queue.Writer.TryWrite(next)) { motion = packet[0] == 2 ? next : null; return; }
            if (packet[0] == 2) return;
        }
        Dispose();
    }
    // Fold only complete adjacent deltas already delivered in this read. Never wait for more.
    internal static int Dispatch(byte[] buffer, int count, Action<byte[]> deliver)
    {
        int pos = 0;
        while (pos + 9 <= count)
        {
            var kind = buffer[pos];
            int first = pos;
            pos += 9;
            if (kind == 0) continue;
            if (kind != 2) { deliver(buffer.AsSpan(first, 9).ToArray()); continue; }
            int dx = BitConverter.ToInt32(buffer, first + 1), dy = BitConverter.ToInt32(buffer, first + 5);
            if (dx is < -65535 or > 65535 || dy is < -65535 or > 65535) throw new IOException("Invalid mouse delta.");
            while (pos + 9 <= count && buffer[pos] == 2)
            {
                int x = BitConverter.ToInt32(buffer, pos + 1), y = BitConverter.ToInt32(buffer, pos + 5);
                if (x is < -65535 or > 65535 || y is < -65535 or > 65535) throw new IOException("Invalid mouse delta.");
                if (dx + x is < -65535 or > 65535 || dy + y is < -65535 or > 65535) break;
                dx += x; dy += y; pos += 9;
            }
            deliver(Input.Packet(2, dx, dy));
        }
        if (pos < count) Buffer.BlockCopy(buffer, pos, buffer, 0, count - pos);
        return count - pos;
    }
    public async Task Pump(Action<byte[]> onPacket, CancellationToken token, bool waitingForSwitch = false)
    {
        if (!verified) throw new AuthenticationException();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var write = Task.Run(async () =>
        {
            var batch = new byte[9 * 32];
            while (await queue.Reader.WaitToReadAsync(stop.Token))
            {
                int length = 0;
                while (length < batch.Length && queue.Reader.TryRead(out var msg))
                {
                    if (msg.Bytes[0] == 2)
                    {
                        lock (gate)
                        {
                            if (ReferenceEquals(msg, motion)) motion = null;
                            if (Stale(msg)) continue;
                        }
                    }
                    if (msg.Bytes.Length > 9)
                    {
                        if (length > 0) await stream.WriteAsync(batch.AsMemory(0, length), stop.Token);
                        length = 0;
                        await stream.WriteAsync(msg.Bytes, stop.Token);
                        continue;
                    }
                    msg.Bytes.CopyTo(batch, length);
                    length += 9;
                }
                if (length > 0) await stream.WriteAsync(batch.AsMemory(0, length), stop.Token);
            }
        }, stop.Token);
        var pulse = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(400));
            while (await timer.WaitForNextTickAsync(stop.Token)) Send(new byte[9]);
        }, stop.Token);
        try
        {
            var data = new byte[9 * 32];
            int pendingBytes = 0;
            while (true)
            {
                // Main scans DDC and changes input before its first packet.
                stop.CancelAfter(waitingForSwitch ? 30000 : 3000);
                try
                {
                    int received = await stream.ReadAsync(data.AsMemory(pendingBytes), stop.Token);
                    if (received == 0) throw new EndOfStreamException();
                    pendingBytes += received;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested && stop.IsCancellationRequested)
                {
                    throw new IOException(waitingForSwitch ? "Main did not finish switching within 30 seconds." : "Connection lost. Input released.");
                }
                waitingForSwitch = false;
                pendingBytes = Dispatch(data, pendingBytes, onPacket);
            }
        }
        finally { stop.Cancel(); Dispose(); try { await Task.WhenAll(write, pulse); } catch (OperationCanceledException) { } }
    }
    public void Dispose() { queue.Writer.TryComplete(); tcp.Dispose(); stream.Dispose(); }
}
