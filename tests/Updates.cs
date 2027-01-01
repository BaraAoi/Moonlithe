using Moonlithe;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

internal static partial class Tests
{
    static void VersionOrder()
    {
        string[] order=["0.5.2","0.5.3-alpha","0.5.3-alpha.1","0.5.3-beta","0.5.3-beta.1","0.5.3-beta.2","0.5.3-beta.11","0.5.3-rc.1","0.5.3","0.5.10","0.6.0-beta.1","0.6.0","1.0.0"];
        for(int i=0;i<order.Length;i++)
            for(int j=0;j<order.Length;j++)
                if(Math.Sign(Updater.Compare(order[i],"v"+order[j])??9)!=i.CompareTo(j))throw new Exception($"FAILED: {order[i]} against {order[j]}");
        Check(true,"versions are ordered as semantic versions");
        Check(Updater.Compare("0.5.3+build","0.5.3")==0 && new[]{"","latest","1.2","1.2.3-","1.2.3-a..b","1.2.3.4","99999999999.0.0"}.All(v=>Updater.Compare(v,"0.5.3")==null),"other tags are no versions");

        static Release Out(string tag,bool early,params string[] files)=>new(Updater.Source,tag,default,files.Select(f=>new ReleaseAsset(f,5,new string('A',64),Updater.Source.Api)).ToArray(),early);
        Release[] list=[Out("0.5.2",false,"Moonlithe-0.5.2-win-x64.zip"),Out("v0.6.0-beta.1",true,"Moonlithe-Ice-0.6.0-beta.1-win-x64.zip","Moonlithe-src.zip"),
            Out("0.5.3",false,"Moonlithe-0.5.3-win-x64.zip"),Out("latest",false,"Moonlithe-9-win-x64.zip")];
        Updater At(string now)=>new("unused","unused",now);
        Check(At("0.5.3-beta.1").Pick(list)?.Release.Tag=="v0.6.0-beta.1","an early version is offered to those who use one");
        Check(At("0.5.2").Pick(list)?.Release.Tag=="0.5.3","and only finished ones to the others");
        Check(At("0.6.0-beta.1").Pick(list)==null && At("0.6.0").Pick(list)==null && At("0.5.3").Pick([])==null,"nothing newer, nothing offered");
        Check(At("0.5.2").Pick([Out("0.5.4-beta.1",false,"Moonlithe-0.5.4-win-x64.zip")])==null,"a forgotten mark of an early release does not matter");
        Throws(()=>At("0.5.2").Pick([Out("0.5.4",false,"source.zip")]),"a release without a package for Windows");
        Throws(()=>At("0.5.2").Pick([Out("0.5.4",false,"Moonlithe-0.5.4-win-x64.zip","Moonlithe-Ice-0.5.4-win-x64.zip")]),"a release with two packages");
        byte[] json=Encoding.UTF8.GetBytes("""[{"tag_name":"1.0.0","draft":true,"assets":[]},{"tag_name":"0.9.0","prerelease":true,"assets":[]}]""");
        Check(Releases.ParseAll(Updater.Source,json) is [{Tag:"0.9.0",Early:true}],"drafts are not releases");
        Throws(()=>Releases.ParseAll(Updater.Source,"{}"u8.ToArray()),"an answer that is no list");
    }

    static async Task Updating()
    {
        VersionOrder();
        string root=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid().ToString("N"));
        string home=Path.Combine(root,"Moon lithe"),store=Path.Combine(root,"update"),built=AppContext.BaseDirectory;
        string[] names=["Moonlithe.exe","Moonlithe.dll","Moonlithe.deps.json","Moonlithe.runtimeconfig.json","Microsoft.Web.WebView2.Core.dll","runtimes/win-x64/native/WebView2Loader.dll"];
        byte[] Pack(Action<ZipArchive>? change=null,string prefix="Moonlithe-Ice/")
        {
            var data=new MemoryStream();
            using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true))
            {
                foreach(var n in names)zip.CreateEntryFromFile(Path.Combine(built,n),prefix+n,CompressionLevel.Fastest);
                void Text(string n,string t){using var w=new StreamWriter(zip.CreateEntry(prefix+n).Open());w.Write(t);}
                Text("engine/sing-box.exe","new core");Text("engine/new/added.txt","added");
                change?.Invoke(zip);
            }
            return data.ToArray();
        }
        Release Out(byte[] data,string? tag=null)=>new(Updater.Source,tag??Edition.Version,default,[new("Moonlithe-Ice-win-x64.zip",data.Length,Convert.ToHexString(SHA256.HashData(data)),new("https://github.com/BaraAoi/Moonlithe/releases/download/x/p.zip"))],true);
        void Install()
        {
            if(Directory.Exists(home))Directory.Delete(home,true);
            Directory.CreateDirectory(home+"/engine");
            foreach(var f in new[]{"Moonlithe.dll","Moonlithe.deps.json","engine/sing-box.exe","mine.txt"})File.WriteAllText(Path.Combine(home,f),"old "+f);
            // Stands in for the old program: it runs, so its file is locked.
            File.Copy(Path.Combine(Environment.SystemDirectory,"cmd.exe"),Path.Combine(home,"Moonlithe.exe"));
        }
        string Read(string f)=>File.ReadAllText(Path.Combine(home,f));
        string Sha(string f)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        bool Untouched()=>Read("Moonlithe.dll")=="old Moonlithe.dll" && Read("engine/sing-box.exe")=="old engine/sing-box.exe" && Sha(home+"/Moonlithe.exe")==Sha(Path.Combine(Environment.SystemDirectory,"cmd.exe"))
            && !File.Exists(home+"/engine/new/added.txt") && !Directory.GetFiles(home,"*.moonlithe-*",SearchOption.AllDirectories).Any();
        Process Old(int seconds)
        {
            var p=Process.Start(new ProcessStartInfo(Path.Combine(home,"Moonlithe.exe"),$"/d /c \"ping -n {seconds+1} 127.0.0.1 >nul\""){UseShellExecute=false,CreateNoWindow=true})!;
            // Windows does not know the file of a process in its first moments.
            for(int i=0;i<100;i++)
            {
                try{if(p.MainModule?.FileName.EndsWith("Moonlithe.exe")==true)break;}catch(System.ComponentModel.Win32Exception){}
                Thread.Sleep(20);p.Refresh();
            }
            return p;
        }
        var app=new Updater(store,home,"0.5.2");
        async Task Fetch(byte[] data,string? tag=null){var r=Out(data,tag);await app.Fetch(r,r.Assets[0],null,default,new FakeGitHub(_=>Bytes(data)));}
        try
        {
            Install();
            byte[] good=Pack();
            await Fetch(good);
            Check(Sha(app.Next+"/Moonlithe.dll")==Sha(Path.Combine(built,"Moonlithe.dll")) && File.ReadAllText(app.Next+"/engine/new/added.txt")=="added" && !File.Exists(store+"/package.zip"),"the new version is unpacked aside");
            Check(Untouched(),"the installed one is not touched yet");

            await Refused(()=>Fetch(good,"9.0.0"),"another version inside than promised");
            Check(!Directory.Exists(app.Next),"what was refused is not left behind");
            void Add(ZipArchive zip,string name){using var w=new StreamWriter(zip.CreateEntry(name).Open());w.Write("x");}
            foreach(var bad in new[]{"Moonlithe-Ice/../evil.txt","../evil.txt","evil.txt","Moonlithe-Ice/a/../../evil.txt","C:/evil.txt","/evil.txt","Moonlithe-Ice/a\\..\\..\\evil.txt","Moonlithe-Ice/a:b.txt","Moonlithe-Ice/con.txt",
                "Moonlithe-Ice/trail./x.txt","Moonlithe-Ice/moonlithe.DLL","Moonlithe-Ice/deep/Moonlithe.exe","Moonlithe-Ice/x.moonlithe-old"})
                await Refused(()=>Fetch(Pack(z=>Add(z,bad))),"archive with "+bad);
            Check(!Directory.GetFiles(root,"evil*",SearchOption.AllDirectories).Any(),"nothing was written outside");
            await Refused(()=>Fetch(Pack(prefix:"a/b/")),"archive with another layout");
            await Refused(()=>Fetch([1,2,3]),"no archive");
            names=names[..^3];await Refused(()=>Fetch(Pack()),"archive without a required file");

            // The whole exchange while the old program still runs.
            await Fetch(good);
            using(var old=Old(1))
            {
                bool told=false;
                using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.Update."+old.Id);
                var serve=Updater.Serve(app.Next,home,old.Id,TimeSpan.FromSeconds(20));
                told=ready.WaitOne(0);
                Check(told && !old.HasExited && Untouched(),"it says that it is ready and waits for the old one");
                Check(await serve==null && old.HasExited,"after the exit the files are replaced");
            }
            Check(Sha(home+"/Moonlithe.exe")==Sha(Path.Combine(built,"Moonlithe.exe")) && Read("engine/sing-box.exe")=="new core" && Read("engine/new/added.txt")=="added" && Read("mine.txt")=="old mine.txt","new files are in place, foreign ones stay");
            Check(!Directory.GetFiles(home,"*.moonlithe-*",SearchOption.AllDirectories).Any(),"no old files are left");

            // One file cannot be replaced: everything goes back.
            Install();
            using(new FileStream(home+"/engine/sing-box.exe",FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                bool failed=false;
                try{await Updater.Swap(app.Next,home,2);}catch(IOException){failed=true;}
                Check(failed,"a file in use stops the exchange");
            }
            Check(Untouched() && !File.Exists(home+"/Microsoft.Web.WebView2.Core.dll"),"and the old version is whole again");

            using(var old=Old(4))
            {
                Check(await Updater.Serve(app.Next,home,old.Id,TimeSpan.FromMilliseconds(300)) is string why && why.Contains("не закрылась") && Untouched(),"an old version that stays open is not replaced");
                old.Kill(true);
            }
            await Refused(()=>Updater.Serve(app.Next,home,Environment.ProcessId,TimeSpan.FromSeconds(1)),"another program is not waited for");
            await Refused(()=>Updater.Serve(home,home,Environment.ProcessId,TimeSpan.FromSeconds(1)),"a folder is not replaced by itself");
            await Refused(()=>Updater.Serve(app.Next,root,Environment.ProcessId,TimeSpan.FromSeconds(1)),"a folder without Moonlithe is not touched");

            // The real new program: it answers for a pair it does not know with a code and without a window.
            using(var helper=Process.Start(new ProcessStartInfo(Path.Combine(built,"Moonlithe.exe")){ArgumentList={"--update",home,Environment.ProcessId.ToString(),"window"},UseShellExecute=false})!)
            {
                bool ended=await Task.Run(()=>helper.WaitForExit(15000));if(!ended)helper.Kill();
                Check(ended && helper.ExitCode==2 && Untouched(),"the program itself refuses a wrong call");
            }
            var stuck=new Updater(store,home,"0.5.2");
            File.Copy(Path.Combine(Environment.SystemDirectory,"where.exe"),stuck.Next+"/Moonlithe.exe",true);
            await Refused(()=>stuck.Launch(false),"a new version that does not start leaves the old one open");

            // While the new version waits, another start is told about it instead of opening the old window.
            using(var old=Old(20))
            using(var helper=Process.Start(new ProcessStartInfo(Path.Combine(built,"Moonlithe.exe")){ArgumentList={"--update",home,old.Id.ToString(),"window"},UseShellExecute=false})!)
            {
                bool Marked(){if(!EventWaitHandle.TryOpenExisting(@"Local\Moonlithe.Updating",out var e))return false;e.Dispose();return true;}
                for(int i=0;i<100 && !Marked() && !helper.HasExited;i++)await Task.Delay(100);
                bool seen=Marked() && !helper.HasExited;
                helper.Kill();helper.WaitForExit();old.Kill(true);
                Check(seen && !Marked() && Untouched(),"the program can be seen updating, and only for that time");
            }

            // The computer is switched off in the middle of the exchange.
            void Half(string name){File.Move(home+"/"+name,home+"/"+name+".moonlithe-old");File.WriteAllText(home+"/"+name,"new "+name);}
            Half("engine/sing-box.exe");
            File.Move(home+"/Moonlithe.deps.json",home+"/Moonlithe.deps.json.moonlithe-old");
            foreach(var left in new[]{"Moonlithe.deps.json","Moonlithe.dll","Moonlithe.exe"})File.WriteAllText(home+"/"+left+".moonlithe-new","new "+left);
            Check(await app.Mend() && Untouched() && Read("Moonlithe.deps.json")=="old Moonlithe.deps.json","after an interrupted exchange the old files return");
            Half("engine/sing-box.exe");File.WriteAllText(home+"/Moonlithe.dll.moonlithe-new","new");
            using(new FileStream(home+"/engine/sing-box.exe",FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                Check(await app.Mend() && File.Exists(home+"/engine/sing-box.exe.moonlithe-old"),"an old file that cannot return yet is kept");
            }
            Check(await app.Mend() && Untouched(),"and returns at the next start");
            Half("engine/sing-box.exe");
            Check(!await app.Mend() && Read("engine/sing-box.exe")=="new engine/sing-box.exe" && !File.Exists(home+"/engine/sing-box.exe.moonlithe-old"),"a finished exchange is not undone");
            Install();File.WriteAllText(home+"/b.moonlithe-new","");
            Check(!await app.Mend() && Untouched(),"copies that were never used are removed");
            string order="";
            using(var watch=new FileSystemWatcher(home){NotifyFilter=NotifyFilters.FileName,IncludeSubdirectories=true})
            {
                watch.Renamed+=(_,e)=>{if(e.OldName!.EndsWith(".moonlithe-new"))lock(watch)order+=" "+Path.GetFileName(e.Name);};
                watch.EnableRaisingEvents=true;
                await Fetch(good);await Updater.Swap(app.Next,home);await Task.Delay(300);
            }
            Check(order.EndsWith(" Moonlithe.exe Moonlithe.dll") && order.Split(' ').Length>5,"the program itself is replaced last:"+order[Math.Max(0,order.Length-90)..]);
            await app.Sweep();
            Check(!Directory.Exists(store),"the unpacked version is removed at the next start");
        }
        finally{for(int i=0;;i++)try{if(Directory.Exists(root))Directory.Delete(root,true);break;}catch(Exception e) when(i<20 && e is IOException or UnauthorizedAccessException){await Task.Delay(200);}}
    }
}
