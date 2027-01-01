using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

record Device(string Name, string Id, IPAddress Address)
{
    public override string ToString() => Name + "    ·    " + Id[..6];
}
static class Pairing
{
    public const int Port = 38762;
    static readonly byte[] Query = "1M1K/3/find"u8.ToArray();
    public static string Id(X509Certificate cert) => cert.GetCertHashString(HashAlgorithmName.SHA256);
    public static bool ValidName(string name) => name.Length is > 0 and <= 24 && name.Trim() == name &&
        name.All(c => char.IsLetterOrDigit(c) || " ._-".Contains(c));
    static bool ValidId(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigit);
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "1M1K");
    public static X509Certificate2 LocalIdentity()
    {
        Directory.CreateDirectory(Folder);
        var keyPath = Path.Combine(Folder, "identity.txt");
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        if (File.Exists(keyPath))
        {
            var id = File.ReadAllText(keyPath);
            foreach (var cert in store.Certificates)
                if (Id(cert) == id && cert.HasPrivateKey) return cert;
            throw new IOException("The saved device key is missing. Reset the identity before pairing again.");
        }
        using var created = Link.Identity();
        store.Add(created);
        File.WriteAllText(keyPath, Id(created));
        return created;
    }

    public static async Task Advertise(Lan local, string name, string id, CancellationToken token)
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Any, Port));
        byte[] reply = Encoding.UTF8.GetBytes("1M1K/3|" + id + "|" + name);
        while (true)
        {
            var q = await socket.ReceiveAsync(token);
            if (local.Allows(q.RemoteEndPoint.Address) && q.Buffer.SequenceEqual(Query))
                await socket.SendAsync(reply, q.RemoteEndPoint, token);
        }
    }
    public static async Task<List<Device>> Search(Lan lan, CancellationToken token, string? wanted = null)
    {
        var devices = new List<Device>();
        using var search = new UdpClient(new IPEndPoint(lan.Address, 0)) { EnableBroadcast = true };
        var broadcast = new IPAddress(lan.Address.GetAddressBytes().Zip(lan.Mask.GetAddressBytes(), (a, b) => (byte)(a | ~b)).ToArray());
        for (int pass = 0; pass < 2; pass++)
        {
            await search.SendAsync(Query, new IPEndPoint(broadcast, Port), token);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
            timer.CancelAfter(650);
            try
            {
                while (devices.Count < 32)
                {
                    var msg = await search.ReceiveAsync(timer.Token);
                    if (msg.RemoteEndPoint.Port != Port || !lan.Allows(msg.RemoteEndPoint.Address) || msg.Buffer.Length > 170) continue;
                    var parts = Encoding.UTF8.GetString(msg.Buffer).Split('|');
                    if (parts.Length != 3 || parts[0] != "1M1K/3" || !ValidId(parts[1]) || !ValidName(parts[2])) continue;
                    if (wanted != null && parts[1] != wanted || devices.Any(d => d.Id == parts[1])) continue;
                    devices.Add(new(parts[2], parts[1], msg.RemoteEndPoint.Address));
                    if (wanted != null) return devices;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
        token.ThrowIfCancellationRequested();
        return devices;
    }
    public static async Task<TcpClient> Accept(Lan lan, string name, string id, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var server = new TcpListener(lan.Address, Port); server.Start(1);
        var advertise = Advertise(lan, name, id, stop.Token);
        try
        {
            while (true)
            {
                var incoming = server.AcceptTcpClientAsync(stop.Token).AsTask();
                if (await Task.WhenAny(incoming, advertise) == advertise) await advertise;
                var client = await incoming;
                if (lan.Allows(((IPEndPoint)client.Client.RemoteEndPoint!).Address)) return client;
                client.Dispose();
            }
        }
        finally { stop.Cancel(); try { await advertise; } catch (OperationCanceledException) { } }
    }
    // Commit to fresh randomness before revealing it. Both screens bind the comparison
    // to the ordered TLS certificates. A remembered peer must match the full stored ID.
    public static async Task<(string Name, string Id, string Digits)> Compare(SslStream tls, bool alt, string name, string? trusted, CancellationToken token)
    {
        var mine = Id(tls.LocalCertificate!); var peer = Id(tls.RemoteCertificate!);
        if (peer == mine || (trusted != null && peer != trusted) || !ValidName(name)) throw new AuthenticationException();
        async Task<byte[]> Exchange(byte[] value)
        {
            await tls.WriteAsync(value, token);
            byte[] other = new byte[value.Length]; await tls.ReadExactlyAsync(other, token); return other;
        }
        var hello = new byte[100]; hello[0] = 3; hello[1] = (byte)(trusted == null ? 0 : 1); Encoding.UTF8.GetBytes(name).CopyTo(hello, 2);
        var reply = await Exchange(hello);
        var theirName = Encoding.UTF8.GetString(reply, 2, 98).TrimEnd((char)0);
        if (reply[0] != 3 || reply[1] != hello[1] || !ValidName(theirName)) throw new AuthenticationException("Pairing differs. Forget this pair on both PCs.");
        if (trusted != null) return (theirName, peer, "");
        byte[] nonce = RandomNumberGenerator.GetBytes(32);
        byte[] commitment = await Exchange(SHA256.HashData(nonce));
        byte[] otherNonce = await Exchange(nonce);
        if (!CryptographicOperations.FixedTimeEquals(commitment, SHA256.HashData(otherNonce))) throw new AuthenticationException();
        byte[] context = Encoding.ASCII.GetBytes(alt ? peer + mine : mine + peer);
        var hash = SHA256.HashData(alt ? [.. context, .. otherNonce, .. nonce] : [.. context, .. nonce, .. otherNonce]);
        return (theirName, peer, (BitConverter.ToUInt64(hash) % 1000000).ToString("D6"));
    }
}
