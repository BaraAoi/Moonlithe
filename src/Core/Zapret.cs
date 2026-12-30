using System.Security.Cryptography;

namespace Moonlithe;

internal static class Zapret
{
    internal const string Conflict="Уже запущен отдельный zapret. Закрой его перед включением правил Moonlithe.";
    static readonly string Root=Path.Combine(Engines.Folder,"zapret");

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

    // Hash the full executable, driver, Lua and blob set against an embedded
    // manifest. Keep read locks through child startup. No user-provided scripts.
    internal sealed class Verified : IDisposable
    {
        readonly List<FileStream> locks=[];
        public Verified()
        {
            try
            {
                using var manifest=new StreamReader(typeof(Zapret).Assembly.GetManifestResourceStream("zapret.sha256")!);
                while(manifest.ReadLine() is string line)
                {
                    var path=line[66..];
                    var file=File.Open(Path.Combine(Root,path),FileMode.Open,FileAccess.Read,FileShare.Read);
                    locks.Add(file);
                    if(Convert.ToHexString(SHA256.HashData(file))!=line[..64])
                        throw new InvalidDataException("Проверка SHA-256 не пройдена для "+path+". Распакуй архив Moonlithe заново.");
                }
            }
            catch {Dispose();throw;}
        }
        public void Dispose(){foreach(var file in locks)file.Dispose();}
    }

    static ManagedChild Launch(EnginePlan plan,bool check)
    {
        if(!plan.Native)throw new InvalidOperationException("Нет правил ALT7.");
        var bin=Path.Combine(Root,"bin");
        var si=new ProcessStartInfo(Path.Combine(bin,"winws2.exe")){
            WorkingDirectory=bin,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        if(check)si.ArgumentList.Add("--intercept=0");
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

    internal static async Task Validate(EnginePlan plan)
    {
        using var locked=new Verified();
        using var child=Launch(plan,true);
        await child.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        if(child.Process.ExitCode!=0)throw new InvalidDataException("Ошибка настройки ALT7. "+child.Error);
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
            if(ready==child.Started.Task)await Task.WhenAny(exit,Task.Delay(450));
            if(ready!=child.Started.Task || child.Exited)
                throw new InvalidOperationException("ALT7 не запущен. "+
                    (child.Error.Length==0?"Проверь доступ к WinDivert и наличие другого zapret.":child.Error));
            return child;
        }
        catch {child.Dispose();throw;}
    }
}
