using Moonlithe;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;

internal static partial class Tests
{
    static async Task<(string Secret,string Public)> Pair()
    {
        using var locked=Engines.LockAndCheck(Engines.Core);
        using var proc=Process.Start(new ProcessStartInfo(locked.Name,"generate wg-keypair")
            {CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true})!;
        var keys=Regex.Matches(await proc.StandardOutput.ReadToEndAsync(),@"[a-zA-Z0-9+/]{43}=");
        await proc.WaitForExitAsync();
        if(proc.ExitCode!=0 || keys.Count!=2)throw new Exception("No WireGuard keypair");
        return (keys[0].Value,keys[1].Value);
    }
    static async Task<bool> Echo(int proxy,string destination,int port,TcpListener server)
    {
        using var cancel=new CancellationTokenSource(6500);
        var token=cancel.Token;
        try
        {
            using var conn=new TcpClient();
            await conn.ConnectAsync(IPAddress.Loopback,proxy,token);
            var stream=conn.GetStream();
            var auth=new byte[2];
            await stream.WriteAsync(new byte[]{5,1,0},token);
            await stream.ReadExactlyAsync(auth,token);
            if(auth[1]!=0) return false;
            byte[] dst=IPAddress.TryParse(destination,out var addr)?[(byte)1,..addr.GetAddressBytes()]
                :[(byte)3,(byte)destination.Length,..Encoding.ASCII.GetBytes(destination)];
            byte[] connect=[5,1,0,..dst,(byte)(port>>8),(byte)port];
            await stream.WriteAsync(connect,token);
            byte[] answer=new byte[4];
            await stream.ReadExactlyAsync(answer,token);
            if(answer[1]!=0)return false;
            await stream.ReadExactlyAsync(new byte[answer[3]==1?6:18],token);
            byte[] data=Encoding.ASCII.GetBytes("GET /local HTTP/1.1\r\nHost: test.invalid\r\n\r\n");
            await stream.WriteAsync(data,token);
            using var origin=await server.AcceptTcpClientAsync(token);
            byte[] received=new byte[data.Length];
            await origin.GetStream().ReadExactlyAsync(received,token);
            // ByeDPI may intentionally change the case/order of HTTP request headers.
            if(!Encoding.ASCII.GetString(received).Contains("GET /local HTTP/1.1",StringComparison.OrdinalIgnoreCase)){
                Console.WriteLine("Unexpected HTTP request in test"); return false;
            }
            await origin.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok"u8.ToArray(),token);
            var response=new byte[12];
            await stream.ReadExactlyAsync(response,token);
            return Encoding.ASCII.GetString(response)=="HTTP/1.1 200";
        }catch(Exception e) when (e is IOException or SocketException or OperationCanceledException){
            Console.WriteLine("Fixture: "+(e is SocketException se?se.SocketErrorCode.ToString():e.GetType().Name));return false;}
    }
    private static partial async Task Network()
    {
        await ModuleSwitch();
        await SubscriptionNetwork();
        int side=Engines.FreePort();
        using var dpi=await Engines.StartProxy(side,false);
        using var alt=await Engines.StartProxy(Engines.FreePort(),true);
        Check(!dpi.Exited && !alt.Exited,"both ByeDPI strategies answer on loopback");
        using var origin=new TcpListener(IPAddress.Loopback,0);origin.Start();
        int port=((IPEndPoint)origin.LocalEndpoint).Port;
        var plan=Settings.Factory().Profile();
        foreach(var mode in Enum.GetValues<Route>())
        {
            plan.Default=mode;
            await Engines.Check(Routing.Build(plan,side));
            Check(true,"sing-box TUN check "+mode);
        }
        try {await Engines.Check("{invalid");throw new Exception("accepted invalid JSON");}
        catch(InvalidDataException){Check(true,"core rejects invalid JSON");}

        // All destinations are loopback. Substitute the fixture's port for TCP 80/443
        // in the test branch so the test never needs a privileged or externally open port.
        foreach(var mode in new[]{Route.Direct,Route.Dpi,Route.Vpn})
        {
            var profile=new Profile{Default=Route.Direct,Rules=[Rule.Create("test","127.0.0.1",mode)]};
            int proxy=Engines.FreePort();
            var config=Routing.Build(profile,side,proxy).Replace("[80,443]","["+port+"]");
            using var core=await Engines.StartCore(config);
            core.Process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Console.WriteLine(Engines.Brief(e.Data));};
            Check(await Echo(proxy,"127.0.0.1",port,origin)==(mode!=Route.Vpn),"local traffic decision "+mode+" without server");
        }

        // Two userspace WireGuard instances exchange an actual HTTP request.
        // On the server only a single reserved test destination can reach our echo socket.
        var left=await Pair();var right=await Pair();
        var client=VpnConfig.Parse(Config(left.Secret,right.Public,"127.0.0.1"));
        using(var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
            client.Port=((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var localServer=JsonSerializer.Serialize(new{
            log=new{level="info"},outbounds=new[]{new {type="direct",tag="local"}},
            endpoints=new[]{new {type="wireguard",tag="server",system=false,address=new[]{"10.77.42.1/24"},
                private_key=right.Secret,listen_port=client.Port,mtu=1380,
                peers=new[]{new{public_key=left.Public,pre_shared_key=client.Psk,allowed_ips=new[]{"10.77.42.2/32"}}}}},
            route=new{rules=new object[]{
                new{ip_cidr="192.0.2.90/32",action="route",outbound="local",override_address="127.0.0.1",override_port=port},
                new{action="reject"}}}
        });
        var testPlan=new Profile{Default=Route.Vpn,Vpn=client,Rules=[Rule.Create("Fixture","192.0.2.90",Route.Vpn)]};
        await Engines.Check(Routing.Build(testPlan,side));
        using var srv=await Engines.StartCore(localServer);
        int input=Engines.FreePort();
        using var cli=await Engines.StartCore(Routing.Build(testPlan,side,input));
        cli.Process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Console.WriteLine(Engines.Brief(e.Data));};
        srv.Process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Console.WriteLine(Engines.Brief(e.Data));};
        Check(await Echo(input,"192.0.2.90",port,origin),"WireGuard encrypted client/server roundtrip");
    }
}
