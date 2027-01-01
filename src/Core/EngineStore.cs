using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Moonlithe;

// What is installed by a link, and where it came from. No keys and no rules here.
internal sealed class EngineState
{
    public string Link {get;set;}="";
    public string Tag {get;set;}="";
    public string Sha {get;set;}="";
    public DateTimeOffset Installed {get;set;}
    [JsonIgnore] public bool Ready=>Regex.IsMatch(Sha??"",@"\A[0-9A-F]{64}\z");
}

internal sealed class EngineSettings
{
    public EngineState Zapret {get;set;}=new();
    public EngineState Telegram {get;set;}=new();
    public bool TelegramOn {get;set;}
    public bool CheckUpdates {get;set;}=true;
    public DateTimeOffset Checked {get;set;}
}

internal sealed class EngineStore
{
    internal static readonly ReleaseLink ZapretSource=new("Flowseal","zapret-discord-youtube"),
        TelegramSource=new("Flowseal","tg-ws-proxy");
    internal static readonly string Folder=Path.Combine(Path.GetDirectoryName(Vault.DefaultPath)!,"engines");
    readonly string folder;
    internal EngineSettings Settings {get;}
    string StateFile=>Path.Combine(folder,"engines.json");
    internal string TelegramFolder=>Path.Combine(folder,"telegram");

    internal EngineStore(string? directory=null)
    {
        folder=directory??Folder;
        Settings=Load();
    }

    EngineSettings Load()
    {
        try
        {
            if(File.Exists(StateFile) && new FileInfo(StateFile).Length<65536
                && JsonSerializer.Deserialize<EngineSettings>(File.ReadAllText(StateFile)) is {Zapret:not null,Telegram:not null} s)return s;
        }
        catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){}
        return new();
    }

    internal void Save()
    {
        Directory.CreateDirectory(folder);
        string temp=StateFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(Settings,new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            File.Move(temp,StateFile,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    // Returns the reason when the installed release cannot be used and the built-in one stays.
    internal string? UseInstalledZapret()
    {
        if(!Settings.Zapret.Ready)return null;
        try{Zapret.Use(ZapretPackage.Open(folder,Settings.Zapret.Sha));return null;}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Zapret.Use(null);
            return $"Загруженный zapret {Settings.Zapret.Tag} повреждён или удалён антивирусом. Работает встроенный {Zapret.BuiltInVersion}.";
        }
    }

    internal static ReleaseAsset PickZapret(Release release)
    {
        if(release.Link.Asset is string name)
            return release.Assets.FirstOrDefault(a=>a.Name==name && a.Name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
                ??throw new InvalidDataException("По ссылке нет ZIP-архива с контрольной суммой GitHub.");
        var archives=release.Assets.Where(a=>a.Name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)).ToArray();
        return archives.FirstOrDefault(a=>a.Name.StartsWith("zapret",StringComparison.OrdinalIgnoreCase))
            ??(archives.Length==1?archives[0]:throw new InvalidDataException($"В релизе {release.Tag} нет ZIP-архива zapret с контрольной суммой GitHub."));
    }

    internal static ReleaseAsset PickTelegram(Release release,Architecture? system=null)
    {
        string name=release.Link.Asset??((system??RuntimeInformation.OSArchitecture)==Architecture.Arm64
            ?"TgWsProxy_windows_arm64.exe":"TgWsProxy_windows.exe");
        return release.Assets.FirstOrDefault(a=>a.Name==name && a.Name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
            ??throw new InvalidDataException($"В релизе {release.Tag} нет файла {name} с контрольной суммой GitHub.");
    }

    // Downloads and unpacks. The running rules are not touched until UseZapret.
    internal async Task<ZapretPackage?> FetchZapret(ReleaseAsset asset,Action<double>? progress,CancellationToken cancel,
        System.Net.Http.HttpMessageHandler? test=null)
    {
        if(asset.Sha==Zapret.BuiltInSha)return null;
        try{return await Task.Run(()=>ZapretPackage.Open(folder,asset.Sha),cancel);}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){}
        string archive=Path.Combine(folder,"zapret-"+Guid.NewGuid().ToString("N")+".zip");
        try
        {
            return await Task.Run(async ()=>{
                await Releases.Download(asset,archive,ZapretPackage.MaxArchive,progress,cancel,test);
                return ZapretPackage.Install(archive,folder);
            },cancel);
        }
        finally{if(File.Exists(archive))File.Delete(archive);}
    }

    internal void UseZapret(Release release,ZapretPackage? package)
    {
        var old=Settings.Zapret;
        Settings.Zapret=new(){Link=release.Link.ToString(),Tag=package==null?"":release.Tag,Sha=package?.Sha??"",Installed=DateTimeOffset.UtcNow};
        try{Save();}catch{Settings.Zapret=old;throw;}
        Zapret.Use(package);
        Prune();
    }

    internal void ResetZapret()
    {
        var old=Settings.Zapret;
        Settings.Zapret=new();
        try{Save();}catch{Settings.Zapret=old;throw;}
        Zapret.Use(null);
        Prune();
    }

    // Parts of downloads that were interrupted by closing Moonlithe.
    internal void Sweep()
    {
        foreach(var (directory,name) in new[]{(folder,@"\Azapret-[0-9a-f]{32}\.zip(?:\.[0-9a-f]{32}\.part)?\z"),(TelegramFolder,@"\Anext\.exe(?:\.[0-9a-f]{32}\.part)?\z")})
        {
            if(!Directory.Exists(directory))continue;
            foreach(string path in Directory.GetFiles(directory))
                if(Regex.IsMatch(Path.GetFileName(path),name))
                    try{File.Delete(path);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
        Prune();
    }

    // Only folders this class has made: a checksum for a name, perhaps with .tmp after it.
    void Prune()
    {
        string root=Path.Combine(folder,"zapret");
        if(!Directory.Exists(root))return;
        foreach(string path in Directory.GetDirectories(root))
        {
            string name=Path.GetFileName(path);
            if(name==Settings.Zapret.Sha || !Regex.IsMatch(name,@"\A[0-9A-F]{64}(?:\.[0-9a-f]{32}\.tmp)?\z"))continue;
            try{Directory.Delete(path,true);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
    }

    // Windows or an antivirus can hold a program for a moment after it has closed.
    internal static async Task Patiently(Action work,int tries=20)
    {
        for(int i=0;;i++)
            try{work();return;}
            catch(Exception e) when(i<tries && (e is IOException or UnauthorizedAccessException)){await Task.Delay(250);}
    }

    // The new file is complete and verified before the running proxy is stopped.
    internal async Task FetchTelegram(Release release,ReleaseAsset asset,Func<Task> stop,Action<double>? progress,CancellationToken cancel,
        System.Net.Http.HttpMessageHandler? test=null)
    {
        string next=Path.Combine(TelegramFolder,"next.exe");
        try
        {
            await Task.Run(()=>Releases.Download(asset,next,160L*1024*1024,progress,cancel,test),cancel);
            using(var file=File.OpenRead(next))
                if(file.ReadByte()!='M' || file.ReadByte()!='Z')throw new InvalidDataException("По ссылке не программа Windows.");
            await stop();
            await Patiently(()=>File.Move(next,TelegramProxy.Program(TelegramFolder),true));
            Settings.Telegram=new(){Link=release.Link.ToString(),Tag=release.Tag,Sha=asset.Sha,Installed=DateTimeOffset.UtcNow};
            Save();
        }
        finally{if(File.Exists(next))File.Delete(next);}
    }
}
