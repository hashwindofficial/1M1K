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
    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => Private(u.Address) && u.PrefixLength >= 8)
    .Select(u => new Lan(u.Address, u.IPv4Mask)).ToArray();
}

sealed class Link : IDisposable
{
    const int Port = 38762;
    public static X509Certificate2 Identity()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=1M1K", key, HashAlgorithmName.SHA256);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddDays(1));
        var blob = cert.Export(X509ContentType.Pfx);
        try { return X509CertificateLoader.LoadPkcs12(blob, (string?)null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(blob); }
    }
    public static string Pin(X509Certificate c) => c.GetCertHashString(HashAlgorithmName.SHA256)[..32];
    public static bool Match(X509Certificate? c, string pin) => c != null && pin.Length == 32 && Pin(c) == pin;
    readonly TcpClient tcp;
    readonly SslStream stream;
    readonly Channel<byte[]> queue = Channel.CreateBounded<byte[]>(2048);
    public Link(TcpClient client, string pin)
    {
        tcp = client; tcp.NoDelay = true;
        stream = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => Match(cert, pin));
    }
    public async Task Authenticate(bool receive, X509Certificate2 self, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(10000);
        if (receive) await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = self,
            ClientCertificateRequired = true,
            EnabledSslProtocols = SslProtocols.Tls13
        }, limit.Token);
        else await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "1M1K",
            ClientCertificates = new X509CertificateCollection { self },
            EnabledSslProtocols = SslProtocols.Tls13
        }, limit.Token);
        if (!stream.IsMutuallyAuthenticated) throw new AuthenticationException();
    }
    public static async Task<Link> Open(bool receive, Lan lan, IPAddress peer, string pin, X509Certificate2 self, CancellationToken token)
    {
        if (!lan.Allows(peer)) throw new IOException("Use two different addresses on the same private subnet.");
        TcpClient client;
        if (receive)
        {
            using var listener = new TcpListener(lan.Address, Port);
            listener.Start(1);
            while (true)
            {
                client = await listener.AcceptTcpClientAsync(token);
                if ((client.Client.RemoteEndPoint as IPEndPoint)?.Address.Equals(peer) == true) break;
                client.Dispose();
            }
        }
        else
        {
            client = new TcpClient(new IPEndPoint(lan.Address, 0));
            try { await client.ConnectAsync(peer, Port, token); } catch { client.Dispose(); throw; }
        }
        var link = new Link(client, pin);
        try { await link.Authenticate(receive, self, token); return link; } catch { link.Dispose(); throw; }
    }
    public void Send(byte[] packet)
    {
        if (!queue.Writer.TryWrite(packet)) Dispose();
    }
    public async Task Pump(Action<byte[]> onPacket, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var write = Task.Run(async () =>
        {
            await foreach (var msg in queue.Reader.ReadAllAsync(stop.Token)) await stream.WriteAsync(msg, stop.Token);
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
                stop.CancelAfter(3000);
                await stream.ReadExactlyAsync(data, stop.Token);
                if (data[0] != 0) onPacket(data);
            }
        }
        finally { stop.Cancel(); Dispose(); try { await Task.WhenAll(write, pulse); } catch (OperationCanceledException) { } }
    }
    public void Dispose() { queue.Writer.TryComplete(); tcp.Dispose(); stream.Dispose(); }
}
