using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Moonlithe;

// A zapret-discord-youtube archive read as data. The same rules as in
// tools/Build-Strategies.ps1, so a newer release works without a new Moonlithe.
// Batch files are only parsed. They are never extracted or started.
internal sealed class ZapretPackage
{
    internal const long MaxArchive=64L*1024*1024;
    const long MaxFile=48L*1024*1024;
    static readonly Regex FileName=new(@"\A(?:bin|lua|lists)/[A-Za-z0-9_][A-Za-z0-9_.-]{0,100}\.(?:exe|sys|dll|lua|bin|txt)\z"),
        ProfileName=new(@"\Ageneral(?: \(([A-Z0-9 ]+)\))?\.bat\z"),
        Section=new("--name=\"(Domain Quic|Discord Voice|Discord Media|Googlevideo|Youtube|Domain TLS)\""),
        Action=new(@"\A--(?:lua-desync|payload|out-range)="),
        SafeAction=new(@"\A--[a-z-]+=[a-zA-Z0-9:,._+=-]+\z"),
        SafeOption=new(@"\A--[a-z0-9-]+(?:=[a-zA-Z0-9_.,=+@:\\() -]+)?\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    // What the command lines of EnginePlan refer to.
    static readonly string[] Required=["bin/winws2.exe","bin/cygwin1.dll","bin/WinDivert.dll","bin/WinDivert64.sys",
        "lua/blobs.lua","lua/zapret-lib.lua","lua/zapret-antidpi.lua","lua/quic-upgrade.lua",
        "lua/wssize-compensate.lua","lua/wssize-retry.lua","lists/ipset-exclude.txt"];

    internal string Sha {get;}
    internal string Root {get;private set;}="";
    internal (string Hash,string Path)[] Files {get;}
    internal Strategy[] Strategies {get;}
    internal Dictionary<string,string[]> Originals {get;}
    readonly string prefix;

    ZapretPackage(string sha,ZipArchive zip)
    {
        Sha=sha;
        if(zip.Entries.Count>2000)throw new InvalidDataException("Слишком много файлов в архиве.");
        var runtime=zip.Entries.Where(e=>e.FullName.EndsWith("bin/winws2.exe",StringComparison.Ordinal)).ToArray();
        if(runtime.Length!=1)throw new InvalidDataException("Это не сборка на zapret2: в архиве нет bin/winws2.exe.");
        prefix=runtime[0].FullName[..^"bin/winws2.exe".Length];
        var files=new List<(string,string)>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in Runtime(zip))
        {
            string path=entry.FullName[prefix.Length..];
            if(entry.Length>MaxFile || !seen.Add(path))throw new InvalidDataException("Неожиданный файл в архиве: "+path);
            using var data=entry.Open();
            files.Add((Convert.ToHexString(SHA256.HashData(data)),path));
        }
        foreach(var need in Required)
            if(!seen.Contains(need))throw new InvalidDataException("В этой версии нет файла "+need+". Нужна новая версия Moonlithe.");
        Files=files.ToArray();
        var profiles=zip.Entries.Where(e=>e.FullName==prefix+e.Name && ProfileName.IsMatch(e.Name))
            .OrderBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).Select(e=>(Name:ProfileName.Match(e.Name).Groups[1] is {Success:true} g?g.Value:"GENERAL",Text:Read(e))).ToArray();
        Strategies=profiles.Select(p=>Scoped(p.Name,p.Text)).ToArray();
        Originals=profiles.ToDictionary(p=>p.Name,p=>Full(p.Name,p.Text));
        foreach(var need in new[]{Moonlithe.Strategies.Initial,"GENERAL"})
            if(Strategies.All(s=>s.Name!=need))throw new InvalidDataException($"В этой версии нет стратегии {need}. Нужна новая версия Moonlithe.");
    }

    IEnumerable<ZipArchiveEntry> Runtime(ZipArchive zip)=>zip.Entries.Where(e=>
        e.FullName.StartsWith(prefix,StringComparison.Ordinal) && FileName.IsMatch(e.FullName[prefix.Length..]));

    static string Read(ZipArchiveEntry entry)
    {
        if(entry.Length>256*1024)throw new InvalidDataException("Слишком большой профиль "+entry.Name+".");
        using var reader=new StreamReader(entry.Open());
        // A caret continues the line in a batch file.
        return Regex.Replace(reader.ReadToEnd(),@"\^\s*"," ");
    }

    static Strategy Scoped(string name,string source)
    {
        var found=new Dictionary<string,string[]>();
        foreach(string section in source.Split("--new"))
        {
            if(Section.Match(section) is not {Success:true} title)continue;
            var actions=new List<string>();
            foreach(string token in Regex.Split(section.Trim(),@"\s+"))
            {
                if(token=="--payload=unknown")break;
                if(!Action.IsMatch(token))continue;
                if(!SafeAction.IsMatch(token))throw new InvalidDataException("Неизвестное действие в стратегии "+name+".");
                actions.Add(token);
            }
            if(actions.Count==0 || !found.TryAdd(title.Groups[1].Value,actions.ToArray()))
                throw new InvalidDataException($"Неожиданный раздел {title.Groups[1].Value} в стратегии {name}.");
        }
        string[] Need(string key)=>found.GetValueOrDefault(key)??throw new InvalidDataException($"В стратегии {name} нет раздела {key}.");
        var zero=Regex.Match(source,"--blob=zero4:(0x[0-9A-F]+)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        return new(name,Need("Domain Quic"),Need("Discord Voice"),Need("Domain TLS"),found.GetValueOrDefault("Discord Media"),
            found.GetValueOrDefault("Youtube"),found.GetValueOrDefault("Googlevideo"),zero.Success?zero.Groups[1].Value:null);
    }

    // The upstream defaults written out, without cmd.exe and service.bat.
    static string[] Full(string name,string source)
    {
        int start=source.IndexOf("--wf-tcp-out=",StringComparison.Ordinal);
        if(start<0)throw new InvalidDataException("В профиле "+name+" нет команды winws2.");
        source=source[start..].Replace("%GameFilterTCP%","12").Replace("%GameFilterUDP%","12")
            .Replace("%LUA%",@"..\lua\").Replace("%LISTS%",@"..\lists\")
            .Replace("%YoutubeWSOptions%",@"--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@..\lua\wssize-compensate.lua --lua-init=@..\lua\wssize-retry.lua")
            .Replace("%YoutubeWSProfile%","--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all --in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x --lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello --lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero --new");
        var result=new List<string>();
        foreach(string part in Regex.Split(source.Trim(),@"\s+(?=--)"))
        {
            string value=part.Replace("\"","");
            // Empty user lists of the upstream defaults.
            if(value.EndsWith("-user.txt",StringComparison.OrdinalIgnoreCase))continue;
            if(!SafeOption.IsMatch(value) || value.Contains(@"..\..") )throw new InvalidDataException("Неизвестный параметр в профиле "+name+".");
            result.Add(value);
        }
        return result.ToArray();
    }

    // The stream stays open for the caller. Its bytes are hashed before the archive is read.
    internal static ZapretPackage Read(Stream file,string? expected=null)
    {
        if(file.Length>MaxArchive)throw new InvalidDataException("Слишком большой архив zapret.");
        file.Position=0;
        string sha=Convert.ToHexString(SHA256.HashData(file));
        if(expected!=null && sha!=expected)throw new InvalidDataException("Архив zapret изменился на диске. Скачай его заново.");
        file.Position=0;
        try
        {
            using var zip=new ZipArchive(file,ZipArchiveMode.Read,leaveOpen:true);
            return new(sha,zip);
        }
        catch(InvalidDataException e) when(e.Source=="System.IO.Compression"){throw new InvalidDataException("Архив zapret повреждён.");}
    }

    internal static string Folder(string engines,string sha)
        =>Regex.IsMatch(sha,@"\A[0-9A-F]{64}\z")?Path.Combine(engines,"zapret",sha):throw new InvalidDataException("Некорректная версия zapret.");
    const string ArchiveName="package.zip";

    // The archive stays next to the files. Everything that runs with administrator rights
    // is compared with it, and the archive itself with the checksum of the release.
    internal static ZapretPackage Install(string archive,string engines)
    {
        using var file=File.Open(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        var package=Read(file);
        string target=Folder(engines,package.Sha);
        if(Directory.Exists(target))
        {
            try{return Open(engines,package.Sha);}
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){Directory.Delete(target,true);}
        }
        string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(temp);
            file.Position=0;
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read,leaveOpen:true))
                foreach(var entry in package.Runtime(zip))
                {
                    string path=Path.Combine(temp,entry.FullName[package.prefix.Length..].Replace('/',Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
            file.Position=0;
            using(var copy=new FileStream(Path.Combine(temp,ArchiveName),FileMode.CreateNew,FileAccess.Write))file.CopyTo(copy);
            Directory.Move(temp,target);
        }
        finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
        return Open(engines,package.Sha);
    }

    internal static ZapretPackage Open(string engines,string sha)
    {
        string root=Folder(engines,sha);
        using var file=File.Open(Path.Combine(root,ArchiveName),FileMode.Open,FileAccess.Read,FileShare.Read);
        var package=Read(file,sha);
        package.Root=root;
        using var check=new Zapret.Verified(root,package.Files);
        return package;
    }
}
