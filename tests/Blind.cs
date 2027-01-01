using Moonlithe;
using System.IO;
using System.Net;
using System.Net.Http;

// Checks written from README before anybody looked into the program, and what they share.
internal static partial class Tests
{
    static void BlindChecks(){BlindRoutes.Run();BlindSubscriptions.Run();BlindChoice.Run();}

    // A subscription from a provider: the names of the servers, s0.host, s1.host and so on.
    static Subscription Sub(string title,string source,params string[] names)
        =>SubscriptionParser.Parse(string.Join('\n',names.Select((n,i)=>SampleUri(n,$"s{i}.{new Uri(source).Host}"))),new(){["profile-title"]=title})
            with {Active=true,Refresh=true,Source=source,Updated=DateTimeOffset.UtcNow};
    // Answers instead of the network. Records what was asked.
    sealed class Fake(Func<HttpRequestMessage,HttpResponseMessage> answer):HttpMessageHandler
    {
        internal readonly List<HttpRequestMessage> Seen=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel){lock(Seen)Seen.Add(request);return Task.FromResult(answer(request));}
    }
    static HttpResponseMessage Text(string body,int status=200)=>new((HttpStatusCode)status){Content=new StringContent(body)};
    // A fresh temporary folder, removed afterwards.
    static void Folder(Action<string> work)
    {
        string path=Directory.CreateDirectory(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"))).FullName;
        try{work(path);}finally{Directory.Delete(path,true);}
    }
}
