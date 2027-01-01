using Moonlithe;
using System.IO;

// Mistakes of the program itself that the blind checks have found. All of them are fixed, and Found.cs checks them in the
// ordinary run. Moonlithe.Tests.exe --known-bugs shows the list. A new one goes here until it is fixed.
internal static partial class Tests
{
    static void KnownBugs()
    {
        int open=0;
        void Expect(string place,string label,Func<string> got,string wanted)
        {
            string now;try{now=got();}catch(Exception e){now=e.GetType().Name+": "+e.Message;}
            if(now!=wanted)open++;
            Console.WriteLine($"{(now==wanted?"FIXED":"BUG  ")} {place}: {label}{(now==wanted?"":$" (expected {wanted}, got {now})")}");
        }
        // The rule is accepted and the page «Проверка» promises VPN, but Routing always sends xray.exe directly.
        // The other engines are refused with an explanation.
        Expect("Model.cs NormalizeApp","xray.exe cannot be a target of a rule",()=>{try{Rule.Create("x","xray.exe",Route.Vpn);return "accepted";}catch(InvalidDataException){return "refused";}},"refused");
        foreach(string name in new[]{"R&D.exe","Pirates!.exe","L'Escalier.exe","Game [x64].exe"})
            Expect("Model.cs NormalizeApp","a program may be called "+name,()=>Rule.Create("x",name,Route.Vpn).Apps[0],name);
        // The line under the name of a rule shows two targets and has to count all the others.
        Expect("Model.cs Rule.Summary","two targets",()=>Rule.Create("x","one.example\ntwo.example",Route.Dpi).Summary,"one.example  ·  two.example");
        Expect("Model.cs Rule.Summary","three targets",()=>Rule.Create("x","one.example\ntwo.example\nthree.example",Route.Dpi).Summary,"one.example  ·  two.example  +1");
        // Reserved addresses: the page «Проверка» says «Локальная сеть», the tunnel sends them to VPN.
        Expect("Routing.cs Build","240.0.0.1 is treated like the preview says",()=>{
            var p=new Profile{Default=Route.Vpn,Vpn=VpnConfig.Parse(Config(Key(),Key()))};
            return p.Preview("240.0.0.1","").Item1+" "+BlindRoutes.Goes(p,"240.0.0.1");},"Direct direct");
        // Only text of 40 and more characters looks like a secret, so a short password stays readable in a message.
        foreach(string text in new[]{"outbounds[1]: {\"password\":\"hunter2\"}","auth failed password=hunter2"})
            Expect("Engines.cs Brief","a message hides a short password",()=>Engines.Brief(text).Contains("hunter2")?"shown":"hidden","hidden");
        // A link inside a link is decoded even when it was not encoded, so its own %20, %2B and %26 change.
        const string list="https://p.example.org/s/TOKEN?key=a%2Bb%26c";
        foreach(string app in new[]{"happ://add/","hiddify://import/","v2raytun://import/"})
            Expect("SubscriptionParser.cs Unwrap",app+" keeps the address",()=>SubscriptionParser.Clean(app+list),list);
        Expect("SubscriptionParser.cs Unwrap","a title with a space",()=>SubscriptionParser.Link(SubscriptionParser.Clean("hiddify://import/https://p.example.org/s/TOKEN#My%20VPN")).AbsolutePath,"/s/TOKEN");
        // «Страна определяется по флагу, названию или городу».
        foreach(string name in new[]{"North Korea","Северная Корея"})
            Expect("CountryData.cs",name+" is not South Korea",()=>Countries.Of(name).Code=="KR"?"KR":"another","another");
        foreach(string code in "LA BN JM BS GI IM KY GL PS YE SO CM".Split(' '))
            Expect("CountryData.cs","the flag of "+code,()=>Countries.Of(char.ConvertFromUtf32(0x1F1A5+code[0])+char.ConvertFromUtf32(0x1F1A5+code[1])+" 1").Code,code);
        Check(open==0,$"{open} known mistakes are still there");
    }
}
