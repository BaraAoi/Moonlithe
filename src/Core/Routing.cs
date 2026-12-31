using System.Net;
using System.Text.RegularExpressions;

namespace Moonlithe;

internal static class Routing
{
    // One TUN, one ordered decision tree. Proxy mode is also used in isolated loopback integration tests.
    public static string Build(Profile p,int dpiPort,int proxyOnlyPort=0,Switchboard? board=null,int gentlePort=0,Relay? relay=null)
    {
        p=p.Validated();relay?.Validate();
        var vpn = p.Uses(Route.Vpn) ? p.Vpn : null;
        var node = p.Uses(Route.Vpn) ? p.Node : null;
        bool configured = vpn!=null || node!=null;
        bool dpi=p.Uses(Route.Dpi);
        bool live=board!=null && node!=null;
        bool switchApps=live && dpiPort>0 && gentlePort>0;
        if(dpiPort is <0 or >65535 || gentlePort is <0 or >65535)throw new InvalidDataException("Проверь порты Анти-DPI.");
        if(dpi && dpiPort is <1 or >65535) throw new InvalidDataException("Проверь локальный порт ByeDPI.");
        var route = new List<object>();
        var dnsRules = new List<object>();
        var outputs = new List<object> { new {type="direct",tag="direct"} };
        var servers = new List<object> {new {type="local",tag="system-dns",prefer_go=true},
            new {type="https",tag="plain-doh",server="1.1.1.1",tls=new {enabled=true,server_name="cloudflare-dns.com"}}};
        var endpoints = new List<object>();
        if (vpn!=null)
        {
            endpoints.Add(vpn.Gateway("vpn"));
        }
        var allNodes=new Dictionary<string,VpnNode>(p.Pins);
        if(live)allNodes[Profile.NodeKey(node!)]=node!;
        else if(node!=null)(node.IsEndpoint?endpoints:outputs).Add(node.Outbound(relay:relay));
        var choices=new List<string>{"direct","vpn"};
        foreach(var pair in allNodes.OrderBy(x=>x.Key))
        {
            string tag="v"+pair.Key;
            (pair.Value.IsEndpoint?endpoints:outputs).Add(pair.Value.Outbound(tag,relay));
            choices.Add(tag);
        }
        void Selector(string tag,IEnumerable<string> options,string target)
            =>outputs.Add(new {type="selector",tag,outbounds=options.ToArray(),@default=target,interrupt_exist_connections=true});
        if(live)Selector("vpn",choices.Skip(2),"v"+Profile.NodeKey(node!));
        if(dpi || switchApps)
        {
            outputs.Add(new {type="socks",tag="dpi",server="127.0.0.1",server_port=dpiPort,version="5",network="tcp"});
            if(gentlePort!=0)outputs.Add(new {type="socks",tag="gentle",server="127.0.0.1",server_port=gentlePort,version="5",network="tcp"});
        }
        string Destination(Rule r)
        {
            if(r.Mode!=Route.Vpn)return "direct";
            if(r.ServerId=="")return "vpn";
            if(!p.Pins.ContainsKey(r.ServerId))throw new InvalidDataException("Закреплённый VPN недоступен. Проверь подписку.");
            return "v"+r.ServerId;
        }
        var selectors=new Dictionary<Rule,string>();
        foreach(var rule in p.Rules)
        {
            string target=Destination(rule);
            if(live && (rule.Mode!=Route.Dpi || switchApps))
            {
                string tag="rule"+selectors.Count;
                Selector(tag,choices,target);
                if(switchApps && (rule.Apps.Length>0 || rule.Addresses.Length>0 || p.AlternateDpi))
                    Selector("http-"+tag,[tag,"dpi","gentle"],rule.Mode==Route.Dpi?(rule.GentleDpi||p.AlternateDpi?"gentle":"dpi"):tag);
                selectors[rule]=tag;
            }
            else selectors[rule]=target;
        }
        if(configured)
        {
            servers.Add(new {type="https",tag="vpn-doh",server="1.1.1.1",detour="vpn",
                tls=new {enabled=true,server_name="cloudflare-dns.com"}});
        }
        if(proxyOnlyPort==0)
        {
            // Do not feed the connections of the sidecars back into the tunnel.
            route.Add(new {process_path_regex=new[]{@"(?i)(^|[\\/])(ciadpi|sing-box|xray)\.exe$"},action="route",outbound="direct"});
            route.Add(new {port=53,action="hijack-dns"});
            route.Add(new {ip_is_private=true,action="route",outbound="direct"});
            route.Add(new {ip_cidr=new[]{"169.254.0.0/16","224.0.0.0/4","255.255.255.255/32","fe80::/10","ff00::/8"},action="route",outbound="direct"});
        }
        route.Add(new {action="sniff",sniffer=new[]{"tls","http","quic"},timeout="350ms"});
        dnsRules.Add(new {domain_suffix=new[]{"local","lan","home.arpa","in-addr.arpa","ip6.arpa"},action="route",server="system-dns"});
        dnsRules.Add(new {domain_regex=new[]{@"^[^.]+\.?$"}, action="route",server="system-dns"});
        var dnsTags=new HashSet<string>();
        void DnsChoice(string[]? names, Route choice,string target="vpn")
        {
            var rule = new Dictionary<string,object>();
            if(names!=null) rule["domain_suffix"]=names;
            if(choice==Route.Vpn && !configured) rule["action"]="reject";
            else
            {
                rule["action"]="route";
                bool selected=live && target.StartsWith("rule",StringComparison.Ordinal);
                if((selected || choice==Route.Vpn && target!="vpn") && dnsTags.Add(target))
                    servers.Add(new {type="https",tag="dns-"+target,detour=target,server="1.1.1.1",tls=new {enabled=true,server_name="cloudflare-dns.com"}});
                rule["server"]=selected?"dns-"+target:choice==Route.Vpn?(target=="vpn"?"vpn-doh":"dns-"+target):choice==Route.Dpi?"plain-doh":"system-dns";
                if (choice==Route.Vpn && vpn is {HasV6:false}) rule["strategy"]="ipv4_only";
            }
            dnsRules.Add(rule);
        }

        void Emit(string? field,string[] targets,Route mode,string target="",bool gentle=false)
        {
            Dictionary<string,object> Match(string? network=null,int[]? ports=null)
            {
                var obj=new Dictionary<string,object>();
                if(field!=null) obj[field]=targets;
                if(network!=null) obj["network"]=network;
                if(ports!=null) obj["port"]=ports;
                return obj;
            }
            void Output(Dictionary<string,object> rule,string dest)
            {
                if(dest=="reject") rule["action"]="reject";
                else {rule["action"]="route";rule["outbound"]=dest;}
                route.Add(rule);
            }
            if(switchApps && (field is "ip_cidr" or "process_path_regex" || field=="domain_suffix" && p.AlternateDpi))
            {
                // In DPI mode the selected SOCKS outbound is TCP-only. It
                // cannot forward QUIC. Direct and VPN modes still allow UDP.
                Output(Match("tcp",[80,443]),"http-"+target);
                Output(Match("udp",[443]),"http-"+target);
                Output(Match(),target);
                return;
            }
            switch(mode)
            {
                case Route.Direct: Output(Match(),target==""?"direct":target);break;
                case Route.Dpi:
                    // HTTP/3 can't be handled by the TCP sidecar. Prompt a TCP retry only for matching sites.
                    Output(Match("udp",[443]),"reject");
                    Output(Match("tcp",[80,443]),gentlePort!=0 && (gentle||p.AlternateDpi)?"gentle":"dpi");
                    Output(Match(),"direct");
                    break;
                case Route.Vpn:
                    if(vpn!=null && !vpn.HasV6)
                    {
                        var v6=Match();v6["ip_version"]=6;Output(v6,"reject");
                    }
                    Output(Match(),configured?(target==""?"vpn":target):"reject");
                    break;
            }
        }
        // A more specific domain always takes priority. A process rule covers the rest of that program.
        foreach(var group in p.Domains().GroupBy(x=>(x.Domain.Length,x.Rule)))
        {
            var domains=group.Select(x=>x.Domain).ToArray();
            var r=group.Key.Rule;
            var mode=r.Mode==Route.Dpi && node!=null && !p.AlternateDpi?Route.Direct:r.Mode;
            Emit("domain_suffix",domains,mode,selectors[r],r.GentleDpi);
            DnsChoice(domains,mode,selectors[r]);
        }
        foreach(var r in p.Rules.Where(r=>r.Addresses.Length>0))
            Emit("ip_cidr",r.Addresses.Select(a=>a+(a.Contains(':')?"/128":"/32")).ToArray(),r.Mode,selectors[r],r.GentleDpi);
        foreach(var r in p.Rules.Where(r=>r.Apps.Length>0))
            Emit("process_path_regex",r.Apps
                .Select(s=>@"(?i)(^|[\\/])"+Regex.Escape(s).Replace(@"\ "," ")+"$").ToArray(),r.Mode,selectors[r],r.GentleDpi);
        Emit(null,[],p.Default);
        DnsChoice(null,p.Default);
        object input = proxyOnlyPort==0
            ? new {type="tun",tag="moon-in",interface_name="Moonlithe",address=new[]{"172.28.252.1/30","fd73:4d4c:1111::1/126"},
                mtu=1380,stack="mixed",auto_route=true,strict_route=true,dns_mode="hijack"}
            : new {type="mixed",tag="test-in",listen="127.0.0.1",listen_port=proxyOnlyPort};
        string config=JsonSerializer.Serialize(new {
            log=new {level="info",timestamp=false},
            dns=new {servers,rules=dnsRules,reverse_mapping=true,final="system-dns"},
            inbounds=new[]{input},outbounds=outputs,endpoints,
            route=new {auto_detect_interface=proxyOnlyPort==0,default_domain_resolver="plain-doh",rules=route,final="direct"}
        });
        return board!=null && node!=null?board.Attach(config):config;
    }
}
