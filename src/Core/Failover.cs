namespace Moonlithe;

// Which server takes the place of one that stopped answering. The limits the user has set stay:
// a chosen country, a chosen subscription, and a server picked by hand is never replaced.
internal static class Failover
{
    internal const int Batch=12,Batches=4;
    // Back: the lost server answers again, nothing is to be done. Next is null when nobody answers.
    // That usually means there is no network at all, so nothing is changed then either.
    internal sealed record Result(Subscription? Next,bool Back=false);

    internal static int[] Candidates(Subscription sub,Profile plan,bool all=false)
    {
        if(!sub.Automatic || plan.Node==null)return [];
        string now=Profile.NodeKey(plan.Node);
        return Enumerable.Range(0,sub.Nodes.Count).Where(sub.Allowed)
            .Select(i=>(Index:i,Key:Profile.NodeKey(sub.Nodes[i])))
            // Only what the running tunnel already holds: then the switch does not restart it.
            .Where(x=>(all || x.Key!=now) && plan.Pins.ContainsKey(x.Key)).DistinctBy(x=>x.Key)
            .OrderBy(x=>sub.Nodes[x.Index].Weak).ThenBy(x=>sub.Ping?.Ms[x.Index]??int.MaxValue).Select(x=>x.Index).ToArray();
    }

    // The common VPN has gone silent.
    internal static async Task<Result> Find(Subscription sub,Profile plan,Func<string[],Task<int?[]>> delays)
    {
        // After sleep or a change of the network all servers are silent for a while, and then all of them answer.
        bool back=false;
        async Task<int?[]> Ask(string[] tags)
        {
            var answers=await delays(["vpn",..tags]);
            back|=answers[0]>0;
            return answers[1..];
        }
        var next=await Fastest(Settle(sub,plan.Node!,null),plan,Candidates(sub,plan),Ask,()=>back);
        return new(back?null:next,back);
    }

    // The fastest of these servers right now, measured through the running tunnel.
    internal static async Task<Subscription?> Fastest(Subscription sub,Profile plan,int[] candidates,Func<string[],Task<int?[]>> delays,Func<bool>? enough=null)
    {
        foreach(var group in candidates.Chunk(Batch).Take(Batches))
        {
            var answers=await delays(group.Select(i=>"v"+Profile.NodeKey(sub.Nodes[i])).ToArray());
            if(enough?.Invoke()==true)return null;
            for(int i=0;i<group.Length;i++)sub=Settle(sub,sub.Nodes[group[i]],answers[i]);
            var alive=group.Zip(answers).Where(x=>x.Second>0).ToArray();
            if(alive.Length>0)return sub with {Index=alive.OrderBy(x=>sub.Nodes[x.First].Weak).ThenBy(x=>x.Second).First().First};
        }
        return null;
    }

    // Writes one new result into the subscription. The rest of the list keeps its old numbers and is measured again later.
    internal static Subscription Settle(Subscription sub,VpnNode node,int? ms)
    {
        string key=Profile.NodeKey(node);
        var measured=(sub.Ping?.Ms??new int?[sub.Nodes.Count]).ToArray();
        for(int i=0;i<measured.Length;i++)if(Profile.NodeKey(sub.Nodes[i])==key)measured[i]=ms;
        return sub with {Ping=(sub.Ping??new PingReport(DateTimeOffset.UtcNow,false,measured)) with {Ms=measured,Recheck=true}};
    }
}
