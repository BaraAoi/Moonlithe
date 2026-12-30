namespace Moonlithe;

internal sealed record DpiSample(string Strategy,ServiceTest[] Tests,ProbeResult[] Results)
{
    internal int Passed=>Results.Count(r=>r.Success);
    internal bool VoicePassed=>Tests.Zip(Results).Any(x=>x.First.Format=="rtc" && x.Second.Success);
    internal bool VoiceTested=>Tests.Any(t=>t.Format=="rtc");
    internal int Latency=>Passed==0?int.MaxValue:(int)Math.Round(Results.Where(r=>r.Success).Average(r=>r.Milliseconds));
    internal string Summary=>$"{Strategy}   ·   {Passed}/{Tests.Length}"+(Passed>0?$"   ·   {Latency} мс":"")
        +(VoiceTested?(VoicePassed?"   ·   Шлюз ✓":"   ·   Шлюз ×"):"");
    // A thumbnail alone must not outrank a working home page or Discord API.
    internal int Services=>Tests.Zip(Results).GroupBy(pair=>pair.First.Discord).Count(group=>{
        var main=group.Where(x=>x.First.Format is "page" or "204" or "gateway" or "socket" or "rtc").ToArray();
        return main.Length>0?main.All(x=>x.Second.Success):group.Any(x=>x.First.Format!="stun" && x.Second.Success);
    });
}

internal sealed record DpiSelection(DpiSample Winner,DpiSample[] Trials,DpiSample[] Confirmations)
{
    internal string[] Preferred=>Ranked(Confirmations).Select(x=>x.Strategy).Take(3).ToArray();
    static IOrderedEnumerable<DpiSample> Ranked(IEnumerable<DpiSample> samples)=>samples
        .OrderByDescending(x=>x.Services).ThenByDescending(x=>x.VoicePassed)
        .ThenByDescending(x=>x.Passed).ThenBy(x=>x.Latency);

    internal static async Task<DpiSelection> Run(ServiceTest[] tests,
        Func<string,Task> activate,
        Func<ServiceTest[],TimeSpan,CancellationToken,Task<ProbeResult[]>> probe,
        Action<string,int,int,bool,DpiSample?> progress,CancellationToken cancel,string[]? priority=null)
    {
        if(tests.Length==0)throw new InvalidOperationException("Нет адресов для проверки.");
        // Defer extra checks (including opening a Discord socket) to the finalists.
        // If only a specific endpoint was selected, keep testing it in round one.
        var quick=tests.Where(t=>!t.Extra || !tests.Any(main=>!main.Extra && main.Discord==t.Discord)).ToArray();
        List<DpiSample> first=[],final=[];
        string? active=null;
        async Task Measure(string[] names,ServiceTest[] targets,List<DpiSample> results,bool confirm)
        {
            foreach(var name in names)
            {
                cancel.ThrowIfCancellationRequested();
                progress(name,results.Count,names.Length,confirm,results.LastOrDefault());
                cancel.ThrowIfCancellationRequested();
                if(active!=name)await activate(name);
                active=name;
                cancel.ThrowIfCancellationRequested();
                var responses=await probe(targets,TimeSpan.FromSeconds(confirm?4:2),cancel);
                cancel.ThrowIfCancellationRequested();
                if(responses.Length!=targets.Length)throw new InvalidDataException("Проверка не завершена.");
                results.Add(new(name,targets,responses));
            }
        }
        var saved=(priority??[]).Where(s=>Strategies.Names.Contains(s)).Distinct().Take(3).ToArray();
        if(saved.Length>0)
        {
            await Measure(saved,tests,final,true);
            var best=Ranked(final).First();
            if(best.Services==tests.Select(t=>t.Discord).Distinct().Count() && best.Passed==tests.Length)
            {
                if(active!=best.Strategy)await activate(best.Strategy);
                cancel.ThrowIfCancellationRequested();
                return new(best,[],final.ToArray());
            }
            final.Clear();
        }
        await Measure(Strategies.Names,quick,first,false);
        var finalists=Ranked(first).Take(3).Select(s=>s.Strategy).ToArray();
        await Measure(finalists,tests,final,true);
        var winner=Ranked(final).First();
        if(active!=winner.Strategy)await activate(winner.Strategy);
        cancel.ThrowIfCancellationRequested();
        return new(winner,first.ToArray(),final.ToArray());
    }
}
