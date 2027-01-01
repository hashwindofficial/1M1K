using System.Net;
using System.Net.Sockets;
class Checks
{
    public static async Task Run()
    {
        void Assert(bool b) { if (!b) throw new Exception("check failed"); }
        var caps = "vcp(02 60(0F 11 12 13) 62)";
        Assert(MonitorProbe.Inputs(caps).SequenceEqual(new uint[] { 15, 17, 18, 19 }));
        Assert(MonitorProbe.Inputs("vcp(02 62)").Length == 0);
        var lan = new Lan(IPAddress.Parse("192.168.1.1"), IPAddress.Parse("255.255.255.0"));
        Assert(lan.Allows(IPAddress.Parse("192.168.1.2")) && !lan.Allows(IPAddress.Parse("192.168.2.2")) && !lan.Allows(IPAddress.Loopback));
        using var one = Link.Identity(); using var two = Link.Identity();
        Assert(!Link.Match(one, Link.Pin(two)));
        foreach (bool wrongClient in new[] { true, false })
        {
            using var limit = new CancellationTokenSource(4500);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var c = new TcpClient();
            await c.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            using var remote = await listener.AcceptTcpClientAsync();
            using var sender = new Link(c, Link.Pin(wrongClient ? two : one));
            using var recipient = new Link(remote, Link.Pin(wrongClient ? two : one));
            var left = sender.Authenticate(false, one, limit.Token);
            var right = recipient.Authenticate(true, two, limit.Token);
            var rejected = wrongClient ? right : left;
            try { await rejected; throw new Exception("Bad pin accepted"); }
            catch (System.Security.Authentication.AuthenticationException) { }
            c.Dispose(); remote.Dispose();
            try { await Task.WhenAll(left, right); } catch (Exception) when (rejected.IsFaulted) { }
        }
        using var timeout = new CancellationTokenSource(9000);
        using var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        using var client = new TcpClient(); await client.ConnectAsync((IPEndPoint)l.LocalEndpoint);
        using var server = await l.AcceptTcpClientAsync();
        using var a = new Link(client, Link.Pin(two)); using var b = new Link(server, Link.Pin(one));
        await Task.WhenAll(a.Authenticate(false, one, timeout.Token), b.Authenticate(true, two, timeout.Token));
        var packet = Input.Packet(2, 5, -8); bool read = false;
        var receive = b.Pump(m => { read = m.SequenceEqual(packet); timeout.Cancel(); }, timeout.Token);
        var send = a.Pump(_ => throw new Exception(), timeout.Token);
        a.Send(packet);
        try { await Task.WhenAll(receive, send); } catch (Exception) when (read) { }
        Assert(read);
    }
}
