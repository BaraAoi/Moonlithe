using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Moonlithe;

internal static class Engines
{
    internal static readonly string Folder = Path.Combine(AppContext.BaseDirectory,"engine");
    public const string Core="sing-box.exe", Dpi="ciadpi.exe", Xray="xray.exe";
    static string Expected(string binary)=>binary switch
    {
        Core=>"A6537F3611A5B3859569D4669CC25668D6989D90B2345782E8B94754A7FD168C",
        Xray=>"AE822A90C80378365C4656B6606B3F226D36AA7CD4C1255C37FB8F031FCAB3EB",
        Dpi=>"EB53CEEEB981CC6735AC24BB1E51E725280B86630E80FDF19DDC4EE4A5B54EF4",
        _=>throw new InvalidOperationException()
    };
    public static FileStream LockAndCheck(string binary)
    {
        var file=File.Open(Path.Combine(Folder,binary),FileMode.Open,FileAccess.Read,FileShare.Read);
        try {
            if(Convert.ToHexString(SHA256.HashData(file))!=Expected(binary))
                throw new InvalidDataException("Проверка SHA-256 не пройдена: "+binary+". Восстанови файл из дистрибутива.");
            return file;
        } catch {file.Dispose(); throw;}
    }
    public static int FreePort()
    {
        using var s=new TcpListener(IPAddress.Loopback,0);s.Start();
        return ((IPEndPoint)s.LocalEndpoint).Port;
    }
    static Process Run(string binary,params string[] args)
    {
        using var file=LockAndCheck(binary);
        var si=new ProcessStartInfo(file.Name) {WorkingDirectory=Folder,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(string arg in args) si.ArgumentList.Add(arg);
        return Process.Start(si) ?? throw new InvalidOperationException("Не удалось запустить "+binary);
    }

    // No tunnel keys on disk, in process arguments, or in the application's history.
    static async Task Feed(Process p,string config)
    {
        await p.StandardInput.WriteAsync(config).WaitAsync(TimeSpan.FromSeconds(10));
        p.StandardInput.Close();
    }
    // A short password does not look like a key. It is known by its name: "password":"…", password=…, password: "…"
    static readonly Regex Secret=new("""
        (?i)("NAMES"\s*:\s*)"(?:[^"\\]|\\.)*"|(\bNAMES=)[^\s&,;"'}\]]+|(\bNAMES:\s*)"[^"]*"
        """.Replace("NAMES","(?:[\\w-]*[_-])?(?:password|passwd|pass|pwd|secret|psk|token|uuid|auth|(?:private|pre_?shared|secret)_?key)"));
    public static string Brief(string raw)
    {
        var text=Regex.Replace(raw,@"(?i)(?:[a-z][a-z0-9.+-]*)://\S+|\b[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\b|[A-Za-z0-9+/_-]{40,}={0,2}","[скрыто]");
        text=Secret.Replace(text,m=>m.Groups[1].Value+m.Groups[2].Value+m.Groups[3].Value+"[скрыто]");
        return text.Length>450?text[^450..].Trim():text.Trim();
    }
    public static Task Check(string json)=>Check(json,Core,"check","--disable-color","-c","stdin");
    internal static Task CheckRelay(string json)=>Check(json,Xray,"run","-test","-c","stdin:");
    static async Task Check(string json,string binary,params string[] args)
    {
        using var proc=Run(binary,args);
        var output=proc.StandardOutput.ReadToEndAsync();
        var error=proc.StandardError.ReadToEndAsync();
        try
        {
            await Feed(proc,json);
            await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            if(proc.ExitCode!=0) throw new InvalidDataException((binary==Core?"sing-box: ":"Xray: ")+Brief(await output+await error));
        }
        finally {if(!proc.HasExited) proc.Kill();}
    }

    public static async Task<ManagedChild> StartProxy(int port,bool alternate)
    {
        string[] baseline=["--split","1","--disorder","3+s","--mod-http=h,d","--auto=torst","--tlsrec","1+s"];
        string[] gentle=["--tlsrec","1+s","--auto=torst","--split","1+s"];
        var child=new ManagedChild(Run(Dpi,["--ip","127.0.0.1","--port",port.ToString(),"--no-udp",..(alternate?gentle:baseline)]));
        try
        {
            child.Process.StandardInput.Close();
            child.Drain();
            await Task.Delay(130);
            for(int i=0;i<15 && !child.Exited;i++)
            {
                try
                {
                    using var socket = new TcpClient();
                    await socket.ConnectAsync(IPAddress.Loopback,port).WaitAsync(TimeSpan.FromMilliseconds(450));
                    await socket.GetStream().WriteAsync(new byte[]{5,1,0});
                    byte[] answer=new byte[2];
                    await socket.GetStream().ReadExactlyAsync(answer).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
                    if(answer[0]==5 && answer[1]==0 && !child.Exited) return child;
                } catch(SocketException) { } catch(TimeoutException) { }
                await Task.Delay(80);
            }
            throw new InvalidOperationException("ByeDPI не запустился. "+child.Error);
        }
        catch {child.Dispose();throw;}
    }

    // The settings go through the input stream, like those of sing-box.
    internal static async Task<ManagedChild> StartRelay(string config,int port)
    {
        var child=new ManagedChild(Run(Xray,"run","-c","stdin:"));
        try
        {
            child.Drain();
            await Feed(child.Process,config);
            for(int i=0;i<60 && !child.Exited;i++)
            {
                try
                {
                    using var socket=new TcpClient();
                    await socket.ConnectAsync(IPAddress.Loopback,port).WaitAsync(TimeSpan.FromMilliseconds(450));
                    if(!child.Exited)return child;
                }
                catch(SocketException){} catch(TimeoutException){}
                await Task.Delay(80);
            }
            throw new InvalidOperationException("Xray не запустился. "+child.Error);
        }
        catch{child.Dispose();throw;}
    }

    // A core together with the Xray that some of its servers need. One Dispose stops both.
    internal static async Task<ManagedChild> StartCore(IEnumerable<VpnNode?> nodes,Func<Relay,string> config)
    {
        var relay=Relay.Create();
        var xray=await Relay.Start(relay,nodes);
        try
        {
            var core=await StartCore(config(relay));
            core.Companion=xray;
            return core;
        }
        catch{xray?.Dispose();throw;}
    }

    public static async Task<ManagedChild> StartCore(string config)
    {
        var child=new ManagedChild(Run(Core,"run","--disable-color","-c","stdin"));
        try
        {
            child.Drain();
            await Feed(child.Process,config);
            var finished=child.Process.WaitForExitAsync();
            var ready=await Task.WhenAny(child.Started.Task,finished,Task.Delay(16000));
            if(ready!=child.Started.Task || child.Exited)
                throw new InvalidOperationException("Ядро не запустилось. "+(child.Error.Length==0?"Проверь доступ к TUN и другие VPN.":child.Error));
            return child;
        }
        catch {child.Dispose();throw;}
    }
}

internal sealed class ManagedChild : IDisposable
{
    // A non-inheritable Windows job closes both network processes if their owner dies.
    [StructLayout(LayoutKind.Sequential)] struct Basic
    {
        public long PerProcess,PerJob;
        public uint Flags;
        public UIntPtr Min,Max;
        public uint Active;
        public UIntPtr Affinity;
        public uint Priority,Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)] struct Extended
    {
        public Basic Basic;
        public ulong Read,Write,Other,ReadBytes,WriteBytes,OtherBytes;
        public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcess,PeakJob;
    }
    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle CreateJobObjectW(IntPtr attributes,IntPtr name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(SafeFileHandle h,int cls,ref Extended info,int length);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
    [DllImport("kernel32.dll")] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr handler,bool add);
    [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint ctrl,uint group);
    readonly SafeFileHandle job;
    public Process Process {get;}
    public TaskCompletionSource Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal ManagedChild? Companion {get;set;}
    public bool Exited=>Process.HasExited || Companion is {Exited:true};
    Task? exit;
    internal Task Exit=>exit??=Process.WaitForExitAsync();
    public string Error {get;private set;}="";
    bool disposed;
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsProcessInJob(IntPtr process,SafeFileHandle job,out bool result);
    // Also true for the children of the child, such as the second process of a one-file package.
    internal bool Owns(int pid)
    {
        try
        {
            using var other=Process.GetProcessById(pid);
            return IsProcessInJob(other.Handle,job,out bool result) && result;
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or Win32Exception){return false;}
    }
    public ManagedChild(Process process)
    {
        Process=process;
        job=CreateJobObjectW(IntPtr.Zero,IntPtr.Zero);
        try
        {
            var info=new Extended {Basic=new Basic{Flags=0x2000}};
            if(job.IsInvalid || !SetInformationJobObject(job,9,ref info,Marshal.SizeOf<Extended>())
                || !AssignProcessToJobObject(job,process.Handle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch {Dispose();throw;}
    }
    public void Drain(bool native=false)
    {
        void Line(object sender,DataReceivedEventArgs args)
        {
            if(args.Data is not string line) return;
            if(line.Contains(native?"windivert initialized. capture is started.":"sing-box started",StringComparison.OrdinalIgnoreCase))
                Started.TrySetResult();
            if(line.Contains("FATAL",StringComparison.OrdinalIgnoreCase) || line.StartsWith("Failed to start",StringComparison.Ordinal) || native && !Started.Task.IsCompleted && line.Length>0)
                Error=Engines.Brief(Error+" "+line);
        }
        Process.ErrorDataReceived+=Line;Process.OutputDataReceived+=Line;
        Process.BeginErrorReadLine();Process.BeginOutputReadLine();
    }
    public async Task GracefulStop()
    {
        if(disposed || Exited) return;
        // Only the GUI-less worker calls this, and only for its own CreateNoWindow process.
        if(AttachConsole((uint)Process.Id))
        {
            try
            {
                if(SetConsoleCtrlHandler(IntPtr.Zero,true) && GenerateConsoleCtrlEvent(0,0))
                    await Task.WhenAny(Process.WaitForExitAsync(),Task.Delay(2500));
            }
            finally {FreeConsole();}
        }
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        Companion?.Dispose();Companion=null;
        try {if(!Process.HasExited) Process.Kill();} catch (InvalidOperationException){} catch(Win32Exception){}
        job.Dispose();
        try {Process.WaitForExit(2000);} catch(InvalidOperationException){}
        Process.Dispose();
    }
}
