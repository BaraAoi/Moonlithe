using Moonlithe;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Text;

internal static partial class Tests
{
    // One opt-in diagnostic for an already-known Discord voice endpoint. Limit
    // WinDivert to this specific test socket on the physical adapter. Never
    // stop existing filters, change routes, use account tokens or join a call.
    static async Task<int> BoundFilter(int adapter,int local,int remote)
    {
        if(adapter<=0 || local is <49152 or >65535 || remote is not (2053 or 2083 or 2087 or 2096 or 8443))return 2;
        var filter=$"--wf-raw-filter=ifIdx=={adapter} and ((outbound and tcp.SrcPort=={local} and tcp.DstPort=={remote}) or (inbound and tcp.DstPort=={local} and tcp.SrcPort=={remote}))";
        var plan=new EnginePlan(new Profile(),[filter,..Strategies.Original("ALT7")],"ALT7");
        using var locked=new Zapret.Verified();
        using var child=Zapret.Launch(plan,false);
        if(await Task.WhenAny(child.Started.Task,child.Process.WaitForExitAsync(),Task.Delay(10000))!=child.Started.Task)return 3;
        await Task.Delay(17000);
        return child.Exited?4:0;
    }

    static async Task DirectVoice(bool original)
    {
        var address=DiscordRtc.Read().Endpoint??throw new InvalidOperationException("No recent voice endpoint");
        if(!DiscordRtc.Allowed(address) || address.Port==443)throw new InvalidOperationException("No dedicated media port");
        var nic=NetworkInterface.GetAllNetworkInterfaces().Single(n=>n.OperationalStatus==OperationalStatus.Up &&
            n.NetworkInterfaceType==NetworkInterfaceType.Ethernet && n.Name=="Ethernet" &&
            n.GetIPProperties().GatewayAddresses.Count>0);
        var index=nic.GetIPProperties().GetIPv4Properties()!.Index;
        var source=nic.GetIPProperties().UnicastAddresses.First(a=>a.Address.AddressFamily==AddressFamily.InterNetwork).Address;
        var dest=(await Dns.GetHostAddressesAsync(address.Host,AddressFamily.InterNetwork)).First(PublicTarget.Allowed);
        using var tunnel=new TcpClient(AddressFamily.InterNetwork);
        const SocketOptionName IP_UNICAST_IF=(SocketOptionName)31;
        tunnel.Client.SetSocketOption(SocketOptionLevel.IP,IP_UNICAST_IF,IPAddress.HostToNetworkOrder(index));
        tunnel.Client.Bind(new IPEndPoint(source,0));
        int port=((IPEndPoint)tunnel.Client.LocalEndPoint!).Port;
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var deadline=new CancellationTokenSource(90000);
        using var check=await VoiceCheck.Create(deadline.Token,((IPEndPoint)listener.LocalEndpoint).Port);
        using var filter=original?Process.Start(new ProcessStartInfo(Environment.ProcessPath!){
            Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,
            Arguments=$"--bound-filter {index} {port} {address.Port}"})??throw new IOException("Filter not started"):null;
        if(filter!=null)await Task.Delay(2500);
        if(filter?.HasExited==true)throw new IOException("Filter did not start: "+filter.ExitCode);
        using var timeout=new CancellationTokenSource(10500);
        var token=timeout.Token;
        bool connected=false;
        async Task Relay()
        {
            while(!token.IsCancellationRequested)
            {
                using var client=await listener.AcceptTcpClientAsync(token);
                var stream=client.GetStream();
                var input=new byte[8192];
                int n=0;
                while(n<input.Length)
                {
                    int got=await stream.ReadAsync(input.AsMemory(n),token);
                    if(got==0)break;
                    n+=got;
                    if(Encoding.ASCII.GetString(input,0,n).Contains("\r\n\r\n"))break;
                }
                if(!Encoding.ASCII.GetString(input,0,n).StartsWith($"CONNECT {address.Host}:{address.Port} HTTP/1.1\r\n",StringComparison.Ordinal))continue;
                await tunnel.ConnectAsync(dest,address.Port,token);
                connected=true;
                Console.WriteLine("Direct Ethernet TCP established. Media port "+address.Port);
                await stream.WriteAsync("HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(),token);
                var network=tunnel.GetStream();
                await Task.WhenAny(network.CopyToAsync(stream,token),stream.CopyToAsync(network,token));
                return;
            }
        }
        var relay=Relay();
        bool passed=false;
        try
        {
            var task=check.Probe(address,token);
            if(await Task.WhenAny(task,relay)==relay)await relay;
            Console.WriteLine(await task);
            passed=connected;
        }
        catch(Exception ex){Console.WriteLine("Direct RTC failed: "+ex.GetType().Name);}
        finally{timeout.Cancel();if(filter!=null)await filter.WaitForExitAsync();}
        if(filter!=null)Console.WriteLine("Scoped filter exit: "+filter.ExitCode);
        Check(passed && (filter==null || filter.ExitCode==0),"direct voice gateway HELLO 8");
    }
}
