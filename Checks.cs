using System.Net;
using System.Net.Sockets;
class Checks
{
    public static async Task Run(int delayMs = 100)
    {
        void Assert(bool b) { if (!b) throw new Exception("check failed"); }
        Assert(MonitorProbe.Label(0x13) == "HDMI 3");
        var delivered = new List<byte[]>();
        byte[] burst = [.. Input.Packet(2, 1, -2), .. Input.Packet(2, 3, 1), .. Input.Packet(3, 0, 0), .. Input.Packet(2, -4, 1), .. Input.Packet(3, 0, 1)];
        var bytes = burst.ToArray();
        Assert(Link.Dispatch(bytes, 41, delivered.Add) == 5);
        Assert(delivered.Count == 3 && delivered[0].SequenceEqual(Input.Packet(2, 4, -1)) && delivered[1][0] == 3 && delivered[2].SequenceEqual(Input.Packet(2, -4, 1)));
        Array.Copy(burst, 41, bytes, 5, 4);
        Assert(Link.Dispatch(bytes, 9, delivered.Add) == 0 && delivered.Last().SequenceEqual(Input.Packet(3, 0, 1)));
        Assert(DisplaySession.NeedsBoost(60, 240) && !DisplaySession.NeedsBoost(239.76, 240) && !DisplaySession.NeedsBoost(400, 240));
        var caps = "vcp(02 60(0F 11 12 13) 62)";
        Assert(MonitorProbe.Inputs(caps).SequenceEqual(new uint[] { 15, 17, 18, 19 }));
        Assert(MonitorProbe.Inputs("vcp(02 62)").Length == 0);
        var lan = new Lan(IPAddress.Parse("192.168.1.1"), IPAddress.Parse("255.255.255.0"));
        Assert(lan.Allows(IPAddress.Parse("192.168.1.2")) && !lan.Allows(IPAddress.Parse("192.168.2.2")) && !lan.Allows(IPAddress.Loopback));
        using var one = Link.Identity(false); using var two = Link.Identity(false);
        Assert(Pairing.ValidName("Main PC") && !Pairing.ValidName("bad|name"));
        using (var limit = new CancellationTokenSource(8000))
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var c = new TcpClient();
            await c.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            using var remote = await listener.AcceptTcpClientAsync();
            using var sender = new Link(c, Pairing.Id(one));
            using var recipient = new Link(remote, Pairing.Id(one));
            var left = sender.Authenticate(false, one, limit.Token);
            var right = recipient.Authenticate(true, two, limit.Token);
            try { await left; throw new Exception("Mismatch accepted"); } catch (System.Security.Authentication.AuthenticationException) { }
            c.Dispose(); remote.Dispose();
            try { await right; } catch (Exception) when (left.IsFaulted) { }
        }
        foreach (bool known in new[] { false, true })
        {
            using var timeout = new CancellationTokenSource(9000 + delayMs);
            using var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            using var client = new TcpClient(); await client.ConnectAsync((IPEndPoint)l.LocalEndpoint);
            using var server = await l.AcceptTcpClientAsync();
            using var a = new Link(client, Pairing.Id(two)); using var b = new Link(server, known ? Pairing.Id(one) : null);
            await Task.WhenAll(a.Authenticate(false, one, timeout.Token), b.Authenticate(true, two, timeout.Token));
            var names = await Task.WhenAll(a.Identify(false, "Main", known ? Pairing.Id(two) : null, timeout.Token), b.Identify(true, "Alt", known ? Pairing.Id(one) : null, timeout.Token));
            Assert(names[0].Name == "Alt" && names[0].Digits == names[1].Digits && names[0].Digits.Length == (known ? 0 : 6));
            await Task.WhenAll(a.CheckMonitor("Test", 17, timeout.Token), b.CheckMonitor("Test", 17, timeout.Token));
            var pending = a.Confirm(true, timeout.Token);
            if (!known) { await Task.Delay(delayMs, timeout.Token); Assert(!pending.IsCompleted); }
            await Task.WhenAll(pending, b.Confirm(true, timeout.Token));
            Assert(a.SupportsSetup && b.SupportsSetup);
            var configs = await Task.WhenAll(a.Exchange(new(new() { { "TEST", 15 } }, true, "TEST", 15), timeout.Token), b.Exchange(new(new() { { "TEST", 17 } }, false, "TEST", 17), timeout.Token));
            Assert(!configs[0].Text && configs[1].Text && configs[0].Displays["TEST"] == 17);
            if (!known)
            {
                var inbox = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
                var reader = b.Pump(m => inbox.Writer.TryWrite(m), timeout.Token);
                a.Send(Input.Packet(2, 99, 99));
                await Task.Delay(40);
                a.Send(Input.Packet(2, 1, -1));
                a.Send(Input.Packet(2, 2, -3));
                a.Send(Input.Packet(3, 0, 0));
                a.Send(Input.Packet(2, -2, 2));
                a.Send(Input.Packet(3, 0, 1));
                var writer = a.Pump(_ => throw new Exception(), timeout.Token);
                foreach (var expected in new[] { Input.Packet(2, 3, -4), Input.Packet(3, 0, 0), Input.Packet(2, -2, 2), Input.Packet(3, 0, 1) })
                    Assert((await inbox.Reader.ReadAsync(timeout.Token)).SequenceEqual(expected));
                var frame = new TextFrame();
                string sample = new string('a', 8100) + " Δ";
                a.SendText(sample);
                string? decoded = null;
                while (decoded == null) decoded = frame.Read(await inbox.Reader.ReadAsync(timeout.Token));
                Assert(decoded == sample);
                var times = new List<double>();
                for (int i = 0; i < 550; i++)
                {
                    var start = System.Diagnostics.Stopwatch.GetTimestamp();
                    a.Send(Input.Packet(2, 1, 1));
                    await inbox.Reader.ReadAsync(timeout.Token);
                    if (i >= 50) times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
                times.Sort();
                Console.WriteLine($"Local TLS handoff (500 samples) median {times[249]:F3} ms, p95 {times[474]:F3} ms");
                timeout.Cancel();
                try { await Task.WhenAll(reader, writer); } catch (Exception) when (timeout.IsCancellationRequested) { }
                continue;
            }
            var packet = Input.Packet(2, 5, -8); bool read = false;
            var receive = b.Pump(m => { read = m.SequenceEqual(packet); timeout.Cancel(); }, timeout.Token, waitingForSwitch: known);
            if (known) { await Task.Delay(4500); Assert(!receive.IsCompleted); }
            var send = a.Pump(_ => throw new Exception(), timeout.Token);
            a.Send(packet);
            try { await Task.WhenAll(receive, send); } catch (Exception) when (read) { }
            Assert(read);
        }
    }
}
