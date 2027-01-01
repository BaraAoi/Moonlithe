using Moonlithe;
using System.IO;
using System.Runtime.CompilerServices;

internal static partial class Tests
{
    // These suites work with the installed program on purpose, so they keep the real folder.
    static readonly string[] Installed=["--network","--youtube","--voice","--voice-direct","--services","--alt7-live","--subscription","--subscription-window"];
    static string? home;
    // Where the program itself would look. Nothing here is opened.
    static readonly (string Stable,string Beta) Real=(Vault.StablePath,Vault.DefaultPath);

    // The user's own settings, subscriptions and engines live in the default folder of the program.
    // It is replaced before any other line runs: a check that forgets its own folder must not reach them.
    [ModuleInitializer]
    internal static void Isolate()
    {
        var args=Environment.GetCommandLineArgs().Skip(1).ToArray();
        // --network with two values is the network child of a live suite; alone it only adds the network checks.
        if(args.Any(a=>Installed.Contains(a) && (a!="--network" || args.Length==3)))return;
        home=Path.GetFullPath(Path.Combine(".cache/tests","home-"+Guid.NewGuid().ToString("N")));
        Unsafe.AsRef(in Vault.StablePath)=Path.Combine(home,"settings.json");
        Unsafe.AsRef(in Vault.DefaultPath)=Path.Combine(home,"settings-ice-beta.json");
        if(!Isolated())throw new InvalidOperationException("The tests still point to the real settings folder.");
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>{try{Directory.Delete(home,true);}catch(DirectoryNotFoundException){}};
    }
    static bool Isolated()=>home!=null && new[]{Vault.StablePath,Vault.DefaultPath,EngineStore.Folder,new SubscriptionStore().FileName}
        .All(p=>p.StartsWith(home+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));

    static void Isolation()
    {
        Check(Isolated(),"checks use their own folder instead of the user's settings");
        SubscriptionStore.DeviceFor(new Uri("https://isolated.example/sub"));
        Check(File.Exists(Path.Combine(home!,"subscription-installation.dpapi")),"the installation identifier of a check stays in that folder");
    }
}
