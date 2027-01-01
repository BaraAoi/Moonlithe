using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Moonlithe;

// A newer Moonlithe from the releases of its own repository. The new version is unpacked aside and
// started from there; it waits for the old one to close, replaces the files and opens the program again.
internal sealed class Updater
{
    internal static readonly ReleaseLink Source=new("BaraAoi","Moonlithe");
    internal const long MaxArchive=256L*1024*1024;
    const long MaxSize=1024L*1024*1024;
    // Files on their way in and out. Nobody else uses such names, so what is left of them can be removed.
    const string In=".moonlithe-new",Out=".moonlithe-old";
    const string Main="Moonlithe.exe";
    static readonly Regex Number=new(@"\Av?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:-([0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*))?(?:\+[0-9A-Za-z.-]+)?\z"),
        Package=new(@"\AMoonlithe[A-Za-z0-9._-]*-win-x64\.zip\z"),
        Part=new(@"\A[A-Za-z0-9_](?:[A-Za-z0-9_. -]{0,100}[A-Za-z0-9_-])?\z"),
        Reserved=new(@"\A(?:con|prn|aux|nul|com\d|lpt\d)(?:\.|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly string[] Required=[Main,"Moonlithe.dll","Moonlithe.deps.json","Moonlithe.runtimeconfig.json","engine/sing-box.exe"];

    readonly string folder,program,version;
    internal string Next=>Path.Combine(folder,"next");
    internal Updater(string? directory=null,string? installed=null,string? current=null)
    {
        folder=directory??Path.Combine(Path.GetDirectoryName(Vault.DefaultPath)!,"update");
        program=Path.TrimEndingDirectorySeparator(installed??AppContext.BaseDirectory);
        version=current??Edition.Version;
    }

    // The order of semantic versions: 0.5.3-beta.2 is before 0.5.3. Null when one of them is no version.
    internal static int? Compare(string a,string b)
    {
        var x=Number.Match(a);var y=Number.Match(b);
        if(!x.Success || !y.Success)return null;
        for(int i=1;i<4;i++)
            if(int.Parse(x.Groups[i].Value).CompareTo(int.Parse(y.Groups[i].Value)) is not 0 and var order)return order;
        if(!x.Groups[4].Success || !y.Groups[4].Success)return y.Groups[4].Success.CompareTo(x.Groups[4].Success);
        string[] p=x.Groups[4].Value.Split('.'),q=y.Groups[4].Value.Split('.');
        for(int i=0;i<Math.Min(p.Length,q.Length);i++)
        {
            bool n=long.TryParse(p[i],out var one),m=long.TryParse(q[i],out var two);
            int order=n&&m?one.CompareTo(two):n!=m?m.CompareTo(n):string.CompareOrdinal(p[i],q[i]);
            if(order!=0)return Math.Sign(order);
        }
        return p.Length.CompareTo(q.Length);
    }

    // Null when nothing is newer. An early version is offered only to those who already use one.
    internal (Release Release,ReleaseAsset Asset)? Pick(IEnumerable<Release> releases)
    {
        bool early=version.Contains('-');
        Release? best=null;
        foreach(var r in releases)
            if((early || !r.Early && !r.Tag.Contains('-')) && Compare(r.Tag,version)>0 && (best==null || Compare(r.Tag,best.Tag)>0))best=r;
        if(best==null)return null;
        var files=best.Assets.Where(a=>Package.IsMatch(a.Name)).ToArray();
        return files.Length==1?(best,files[0]):throw new InvalidDataException($"Вышла версия {best.Tag}, но в релизе нет архива для Windows с контрольной суммой GitHub.");
    }

    // The programs of the archive end up in Next. The running version is not touched.
    internal async Task Fetch(Release release,ReleaseAsset asset,Action<double>? progress,CancellationToken cancel,System.Net.Http.HttpMessageHandler? test=null)
    {
        string archive=Path.Combine(folder,"package.zip");
        try
        {
            await Task.Run(async ()=>{
                Writable();
                await Releases.Download(asset,archive,MaxArchive,progress,cancel,test);
                Unpack(archive,Next);
                string? inside=FileVersionInfo.GetVersionInfo(Path.Combine(Next,"Moonlithe.dll")).ProductVersion;
                if(inside==null || Compare(inside,release.Tag)!=0)throw new InvalidDataException($"В архиве релиза {release.Tag} лежит версия {inside??"без номера"}. Обновление остановлено.");
            },cancel);
        }
        catch
        {
            if(Directory.Exists(Next))Directory.Delete(Next,true);
            throw;
        }
        finally{if(File.Exists(archive))File.Delete(archive);}
    }

    void Writable()
    {
        string probe=Path.Combine(program,Guid.NewGuid().ToString("N")+In);
        try{using(new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}}
        catch(Exception e) when(e is UnauthorizedAccessException or IOException)
        {
            throw new InvalidDataException("Windows не даёт менять файлы в папке "+program+". Перенеси Moonlithe в обычную папку или скачай новую версию со страницы релиза.");
        }
    }

    internal static void Unpack(string archive,string target)
    {
        if(Directory.Exists(target))Directory.Delete(target,true);
        using var zip=ZipFile.OpenRead(archive);
        if(zip.Entries.Count>4000 || zip.Entries.Sum(e=>e.Length)>MaxSize)throw new InvalidDataException("Неожиданный размер архива.");
        var roots=zip.Entries.Where(e=>e.Name==Main).Select(e=>e.FullName[..^Main.Length]).ToArray();
        if(roots.Length!=1 || roots[0].Count(c=>c=='/')>1)throw new InvalidDataException("В архиве нет программы Moonlithe.");
        var files=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in zip.Entries.Where(e=>e.Name!=""))
        {
            string path=entry.FullName.StartsWith(roots[0],StringComparison.Ordinal)?entry.FullName[roots[0].Length..]:"";
            var parts=path.Split('/');
            if(parts.Length>8 || parts.Any(p=>!Part.IsMatch(p) || Reserved.IsMatch(p)) || path.EndsWith(In) || path.EndsWith(Out) || !files.TryAdd(path,entry))
                throw new InvalidDataException("Неожиданный файл в архиве: "+entry.FullName);
        }
        foreach(var need in Required)if(!files.ContainsKey(need))throw new InvalidDataException("В архиве нет файла "+need+".");
        foreach(var (path,entry) in files)
        {
            string file=Path.Combine(target,path.Replace('/',Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            entry.ExtractToFile(file);
        }
    }

    // Starts the new version and returns when it waits for this one to close.
    internal async Task Launch(bool resume)
    {
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(Environment.ProcessId));
        var start=new ProcessStartInfo(Path.Combine(Next,Main)){UseShellExecute=false,WorkingDirectory=folder};
        foreach(var a in new[]{"--update",program,Environment.ProcessId.ToString(),resume?"rules":"window"})start.ArgumentList.Add(a);
        using var helper=Process.Start(start)??throw new InvalidDataException("Windows не запустила новую версию.");
        bool waits=await Task.Run(()=>{
            for(int i=0;i<100 && !helper.HasExited;i++)if(ready.WaitOne(200))return true;
            return false;
        });
        if(waits)return;
        try{if(!helper.HasExited)helper.Kill();}catch(InvalidOperationException){}
        throw new InvalidDataException("Новая версия не запустилась, осталась прежняя. Возможно, ей нужна более новая .NET или мешает антивирус.");
    }
    static string Signal(int pid)=>@"Local\Moonlithe.Update."+pid;

    // Runs in the new version, from Next. Returns the reason when the old files stay.
    internal static async Task<string?> Serve(string source,string target,int pid,TimeSpan limit)
    {
        source=Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));target=Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        if(source.Equals(target,StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(target,Main)) || !File.Exists(Path.Combine(target,"Moonlithe.dll")))
            throw new InvalidDataException("Обновлять нечего.");
        using(var old=Process.GetProcessById(pid))
        {
            // Only the program whose files are replaced.
            if(!string.Equals(old.MainModule?.FileName,Path.Combine(target,Main),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Обновлять нечего.");
            var closed=old.WaitForExitAsync();
            if(EventWaitHandle.TryOpenExisting(Signal(pid),out var ready))using(ready)ready.Set();
            if(await Task.WhenAny(closed,Task.Delay(limit))!=closed)return "Прежняя версия не закрылась.";
        }
        try{await Swap(source,target);return null;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return Engines.Brief(e.Message);}
    }

    // The program itself comes last. Until then an interrupted exchange leaves the old one, and it can put everything back.
    static int Turn(string name)=>name switch{"Moonlithe.dll"=>3,Main=>2,"Moonlithe.deps.json" or "Moonlithe.runtimeconfig.json"=>1,_=>0};

    // Everything is copied first. Then only names change, and they change back if one of them does not.
    internal static async Task Swap(string source,string target,int tries=80)
    {
        var files=Directory.GetFiles(source,"*",SearchOption.AllDirectories).Select(f=>Path.GetRelativePath(source,f)).OrderBy(Turn).ToArray();
        var added=new List<string>();
        Clean(target,Out);
        // They would be taken for the files of this exchange.
        if(Marked(target,Out).Length!=0)throw new IOException("Файлы прошлого обновления ещё заняты. Перезагрузи компьютер и попробуй снова.");
        try
        {
            foreach(var name in files)
            {
                string file=Path.Combine(target,name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(Path.Combine(source,name),file+In,true);
            }
            foreach(var name in files)
            {
                string file=Path.Combine(target,name);
                bool had=File.Exists(file);
                // An engine or an antivirus may hold a file for some seconds after the exit.
                if(had)await EngineStore.Patiently(()=>File.Move(file,file+Out,true),tries);
                else added.Add(file);
                await EngineStore.Patiently(()=>File.Move(file+In,file),tries);
            }
        }
        catch
        {
            bool whole=await Undo(target,tries);
            foreach(var file in added.Where(File.Exists))
                try{await EngineStore.Patiently(()=>File.Delete(file),tries);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            // What is left tells the next start that there is something to put back.
            if(whole)Clean(target,In);
            throw;
        }
        Clean(target,Out);
    }
    // False when one of the old files could not return. The others do.
    static async Task<bool> Undo(string target,int tries)
    {
        bool whole=true;
        foreach(var old in Marked(target,Out))
        {
            string file=old[..^Out.Length];
            // A file in use cannot be written over, but it can be renamed.
            try{await EngineStore.Patiently(()=>{if(File.Exists(file))File.Move(file,file+In,true);File.Move(old,file);},tries);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){whole=false;}
        }
        return whole;
    }
    static string[] Marked(string target,string mark)
    {
        try{return Directory.GetFiles(target,"*"+mark,new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true});}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return [];}
    }
    static void Clean(string target,string mark)
    {
        foreach(var file in Marked(target,mark))
            try{File.Delete(file);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }

    // Before the window opens. New files next to old ones mean that the exchange was cut off, for example by
    // switching off the computer. Without new ones it was finished. True when the old version was put back.
    internal async Task<bool> Mend()
    {
        if(!Directory.Exists(folder))return false;
        bool cut=Marked(program,In).Length!=0 && Marked(program,Out).Length!=0;
        if(cut && !await Undo(program,8))return true;
        Clean(program,In);Clean(program,Out);
        return cut;
    }

    // The unpacked version is not needed any more.
    internal async Task Sweep()
    {
        if(!Directory.Exists(folder))return;
        await Task.Run(async ()=>{
            // The helper closes a moment after it has opened this window.
            try{await EngineStore.Patiently(()=>{if(Directory.Exists(folder))Directory.Delete(folder,true);});}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        });
    }
}
