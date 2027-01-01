using System.Security.Cryptography;
using System.Net.NetworkInformation;

namespace Moonlithe;

internal static class Zapret
{
    internal const string Conflict="Уже запущен отдельный zapret. Закрой его перед включением правил Moonlithe.";
    // The release the embedded manifest was made from. See build.ps1.
    internal const string BuiltInVersion="2.0.0",
        BuiltInSha="D684DD566FF286A4C4FC5615E06455058859F01E98142E2853468A9509AC3D70";
    static volatile ZapretPackage? package;
    internal static ZapretPackage? Package=>package;
    static string Root=>package?.Root??Path.Combine(Engines.Folder,"zapret");

    // Null goes back to the build that comes with Moonlithe. Never while a filter is running.
    internal static void Use(ZapretPackage? next){package=next;Strategies.Use(next);}

    internal static bool IsRunning(int except=0)
    {
        foreach(string name in new[]{"winws","winws2"})
        {
            var processes=Process.GetProcessesByName(name);
            try { if(processes.Any(x=>x.Id!=except))return true; }
            finally {foreach(var process in processes)process.Dispose();}
        }
        return false;
    }

    // Hash the full executable, driver, Lua and blob set against the embedded manifest
    // or the verified release archive. Keep read locks through child startup.
    // No user-provided scripts.
    internal sealed class Verified : IDisposable
    {
        readonly List<FileStream> locks=[];
        static IEnumerable<(string Hash,string Path)> Manifest()
        {
            using var manifest=new StreamReader(typeof(Zapret).Assembly.GetManifestResourceStream("zapret.sha256")!);
            while(manifest.ReadLine() is string line)yield return (line[..64],line[66..]);
        }
        public Verified():this(Root,package?.Files??Manifest()){}
        internal Verified(string root,IEnumerable<(string Hash,string Path)> files)
        {
            try
            {
                foreach(var (hash,path) in files)
                {
                    var file=File.Open(Path.Combine(root,path),FileMode.Open,FileAccess.Read,FileShare.Read);
                    locks.Add(file);
                    if(Convert.ToHexString(SHA256.HashData(file))!=hash)
                        throw new InvalidDataException("Проверка SHA-256 не пройдена для "+path+". "+(root.StartsWith(Engines.Folder,StringComparison.OrdinalIgnoreCase)?
                            "Распакуй архив Moonlithe заново.":"Скачай zapret заново в разделе «Движки»."));
                }
            }
            catch {Dispose();throw;}
        }
        public void Dispose(){foreach(var file in locks)file.Dispose();}
    }

    internal static ManagedChild Launch(EnginePlan plan,bool check)
    {
        if(!plan.Native)throw new InvalidOperationException("Нет правил zapret.");
        var bin=Path.Combine(Root,"bin");
        var si=new ProcessStartInfo(Path.Combine(bin,"winws2.exe")){
            WorkingDirectory=bin,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        if(check)si.ArgumentList.Add("--intercept=0");
        if(plan.Tunnel)
        {
            // A direct connection relayed by sing-box passes through the virtual
            // adapter and the physical adapter. Only handle the latter.
            int index=check?123:NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n=>n.Name=="Moonlithe" && n.OperationalStatus==OperationalStatus.Up)
                ?.GetIPProperties().GetIPv4Properties()?.Index??0;
            si.ArgumentList.Add(TunnelExclusion(index));
        }
        foreach(string arg in plan.NativeArgs)si.ArgumentList.Add(arg);
        var child=new ManagedChild(Process.Start(si) ?? throw new InvalidOperationException("Не запущен winws2."));
        try
        {
            child.Process.StandardInput.Close();
            child.Drain(native:true);
            return child;
        }
        catch{child.Dispose();throw;}
    }

    internal static string TunnelExclusion(int index)=>index>0
        ? "--wf-raw-filter=ifIdx!="+index.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : throw new InvalidOperationException("Не найден сетевой адаптер Moonlithe для разделения трафика.");

    internal static async Task Validate(EnginePlan plan)
    {
        using var locked=new Verified();
        using var child=Launch(plan,true);
        await child.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        if(child.Process.ExitCode!=0)throw new InvalidDataException("Ошибка настройки "+plan.StrategyName+". "+child.Error);
    }

    internal static async Task<ManagedChild> Start(EnginePlan plan)
    {
        if(IsRunning())throw new InvalidOperationException(Conflict);
        using var locked=new Verified();
        var child=Launch(plan,false);
        try
        {
            var exit=child.Process.WaitForExitAsync();
            var ready=await Task.WhenAny(child.Started.Task,exit,Task.Delay(16000));
            if(ready==child.Started.Task)await Task.WhenAny(exit,Task.Delay(150));
            if(ready!=child.Started.Task || child.Exited)
                throw new InvalidOperationException("Не удалось запустить "+plan.StrategyName+". "+
                    (child.Error.Length==0?"Проверь доступ к WinDivert и наличие другого zapret.":child.Error));
            return child;
        }
        catch {child.Dispose();throw;}
    }
}
