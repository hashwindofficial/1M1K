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
            AllowTlsResume = false,
            EnabledSslProtocols = SslProtocols.Tls13
        }, limit.Token);
        else await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "1M1K",
            ClientCertificates = new X509CertificateCollection { self },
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
    public async Task Pump(Action<byte[]> onPacket, CancellationToken token, bool waitingForSwitch = false)
    {
        if (!verified) throw new AuthenticationException();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var write = Task.Run(async () =>
        {
            await foreach (var msg in queue.Reader.ReadAllAsync(stop.Token))
            {
                lock (gate)
                {
                    if (ReferenceEquals(msg, motion)) motion = null;
                    if (msg.Bytes[0] == 2 && Stale(msg)) continue;
                }
                await stream.WriteAsync(msg.Bytes, stop.Token);
            }
        }, stop.Token);
        var pulse = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(400));
            while (await timer.WaitForNextTickAsync(stop.Token)) Send(new byte[9]);
        }, stop.Token);
        try
        {
            while (true)
            {
                var data = new byte[9];
                // Main scans DDC and changes input before its first packet.
                stop.CancelAfter(waitingForSwitch ? 30000 : 3000);
                try { await stream.ReadExactlyAsync(data, stop.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested && stop.IsCancellationRequested)
                {
                    throw new IOException(waitingForSwitch ? "Main did not finish switching within 30 seconds." : "Connection lost. Input released.");
                }
                waitingForSwitch = false;
                if (data[0] != 0) onPacket(data);
            }
        }
        finally { stop.Cancel(); Dispose(); try { await Task.WhenAll(write, pulse); } catch (OperationCanceledException) { } }
    }
    public void Dispose() { queue.Writer.TryComplete(); tcp.Dispose(); stream.Dispose(); }
}
