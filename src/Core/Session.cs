using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Moonlithe;

internal sealed record Request(Profile Plan,int Port);

// The UI stays at desktop privilege. Only the TUN worker needs UAC.
// The pipe carries typed rules, never commands, executable paths, or arbitrary sing-box JSON.
internal sealed class Session : IDisposable
{
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint id);
    NamedPipeServerStream? channel;
    StreamReader? reader;
    StreamWriter? writer;
    Process? worker;
    ManagedChild? proxy;
    int port;
    bool alternate;
    public bool Active {get;private set;}
    public bool Healthy => Active && worker is {HasExited:false} && proxy is not {Exited:true};
    static StreamWriter Writer(Stream s)=>new(s,new UTF8Encoding(false),4096,true){AutoFlush=true};
    static StreamReader Reader(Stream s)=>new(s,Encoding.UTF8,false,4096,true);

    public static async Task<int> Serve(string token,int controller)
    {
        if(!Guid.TryParseExact(token,"N",out _))return 1;
        ManagedChild? engine=null;
        using var pipe=new NamedPipeClientStream(".","moonlithe-"+token, PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(12000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var id) || id!=controller)return 2;
            using var parent=Process.GetProcessById(controller);
            if(!string.Equals(parent.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return 3;
            using var input=Reader(pipe);
            using var output=Writer(pipe);
            while(true)
            {
                var next=input.ReadLineAsync();
                if(engine!=null && await Task.WhenAny(next,engine.Process.WaitForExitAsync())!=next) return 4;
                var line=await next;
                if(line==null || line=="stop")break;
                if(line.Length>1500000)return 5;
                try
                {
                    var r=JsonSerializer.Deserialize<Request>(line) ?? throw new InvalidDataException("Пустой профиль.");
                    var json=Routing.Build(r.Plan,r.Port);
                    await Engines.Check(json);
                    if(engine!=null){await engine.GracefulStop();engine.Dispose();engine=null;}
                    engine=await Engines.StartCore(json);
                    await output.WriteLineAsync("ok");
                }
                catch(Exception e)
                {
                    await output.WriteLineAsync("error "+Engines.Brief(e.Message).ReplaceLineEndings(" "));
                    break;
                }
            }
            return 0;
        }
        catch{return 6;}
        finally
        {
            if(engine!=null){ try{await engine.GracefulStop();} finally{engine.Dispose();} }
        }
    }

    async Task ConnectWorker()
    {
        string token=Guid.NewGuid().ToString("N");
        channel=new NamedPipeServerStream("moonlithe-"+token,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        var si=new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=true,Verb="runas",
            WorkingDirectory=AppContext.BaseDirectory,Arguments=$"--network {token} {Environment.ProcessId}"};
        worker=Process.Start(si) ?? throw new InvalidOperationException("Не запущен сетевой процесс.");
        var connect=channel.WaitForConnectionAsync();
        if(await Task.WhenAny(connect,worker.WaitForExitAsync(),Task.Delay(16000))!=connect)
            throw new InvalidOperationException("Сетевой процесс не ответил. Нужен запуск от той же учётной записи Windows.");
        await connect;
        if(!GetNamedPipeClientProcessId(channel.SafePipeHandle,out var pid)||pid!=worker.Id)
            throw new InvalidOperationException("Ошибка проверки сетевого процесса.");
        writer=Writer(channel);
        reader=Reader(channel);
    }

    public async Task Apply(Profile p)
    {
        if (!p.Uses(Route.Vpn) && !p.Uses(Route.Dpi)) {await Stop();return;}
        p.Validated();
        if(!p.Uses(Route.Vpn)) p.Vpn=null;
        bool need=p.Uses(Route.Dpi);
        bool rotate=need && (proxy==null||proxy.Exited||alternate!=p.AlternateDpi);
        int nextPort=rotate?Engines.FreePort():port;
        var json=Routing.Build(p,nextPort);
        await Task.Run(()=>Engines.Check(json));
        ManagedChild? replacement=null;
        try
        {
            if(worker==null)await ConnectWorker();
            if(rotate) replacement=await Task.Run(()=>Engines.StartProxy(nextPort,p.AlternateDpi));
            await writer!.WriteLineAsync(JsonSerializer.Serialize(new Request(p,nextPort))).WaitAsync(TimeSpan.FromSeconds(8));
            var status=await reader!.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(40));
            if(status!="ok")throw new InvalidOperationException(status?.Replace("error ","")??"Сетевой процесс завершился.");
            if(!need||rotate){proxy?.Dispose();proxy=replacement;replacement=null;}
            port=nextPort;
            alternate=p.AlternateDpi;
            Active=true;
        }
        catch
        {
            replacement?.Dispose();
            await Stop();throw;
        }
    }
    public async Task Stop()
    {
        Active=false;
        try
        {
            if(writer!=null && channel?.IsConnected==true) await writer.WriteLineAsync("stop").WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch(Exception e) when (e is IOException or ObjectDisposedException or TimeoutException){}
        finally
        {
            channel?.Dispose();
            if(worker!=null) await Task.WhenAny(worker.WaitForExitAsync(),Task.Delay(4500));
            Dispose();
        }
    }
    public void Dispose()
    {
        Active=false;
        channel?.Dispose();channel=null; reader=null;writer=null;
        worker?.Dispose();worker=null;
        proxy?.Dispose();proxy=null;
    }
}
