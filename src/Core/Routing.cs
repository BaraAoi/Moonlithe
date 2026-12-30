using System.Net;
using System.Text.RegularExpressions;

namespace Moonlithe;

internal static class Routing
{
    // One TUN, one ordered decision tree. Proxy mode is also used in isolated loopback integration tests.
    public static string Build(Profile p,int dpiPort,int proxyOnlyPort=0)
    {
        p=p.Validated();
        var vpn = p.Uses(Route.Vpn) ? p.Vpn : null;
        var vless = p.Uses(Route.Vpn) ? p.Vless : null;
        bool configured = vpn!=null || vless!=null;
        bool dpi=p.Uses(Route.Dpi);
        if(dpi && dpiPort is <1 or >65535) throw new InvalidDataException("Проверь локальный порт ByeDPI.");
        var route = new List<object>();
        var dnsRules = new List<object>();
        var outputs = new List<object> { new {type="direct",tag="direct"} };
        var servers = new List<object> {new {type="local",tag="system-dns",prefer_go=true},
            new {type="https",tag="plain-doh",server="1.1.1.1",tls=new {enabled=true,server_name="cloudflare-dns.com"}}};
        var endpoints = new List<object>();
        if (vpn!=null)
        {
            var peer=new Dictionary<string,object> {
                ["address"]=vpn.Endpoint, ["port"]=vpn.Port, ["public_key"]=vpn.PublicKey,
                ["persistent_keepalive_interval"]=vpn.KeepAlive,
                ["allowed_ips"]=vpn.HasV6 ? new[]{"0.0.0.0/0","::/0"} : new[]{"0.0.0.0/0"}
            };
            if(vpn.Psk!=null) peer["pre_shared_key"]=vpn.Psk;
            endpoints.Add(new { type="wireguard",tag="vpn",system=false,address=vpn.Address,
                private_key=vpn.PrivateKey,mtu=vpn.Mtu,peers=new[]{peer},domain_resolver="plain-doh" });
        }
        if(vless!=null)outputs.Add(vless.Outbound());
        if(configured)
        {
            servers.Add(new {type="https",tag="vpn-doh",server="1.1.1.1",detour="vpn",
                tls=new {enabled=true,server_name="cloudflare-dns.com"}});
        }
        if(dpi) outputs.Add(new { type="socks",tag="dpi",server="127.0.0.1",server_port=dpiPort,version="5",network="tcp" });
        if(proxyOnlyPort==0)
        {
            // Do not feed the sidecar's connections back into itself.
            route.Add(new {process_path_regex=new[]{@"(?i)(^|[\\/])(ciadpi|sing-box)\.exe$"},action="route",outbound="direct"});
            route.Add(new {port=53,action="hijack-dns"});
            route.Add(new {ip_is_private=true,action="route",outbound="direct"});
            route.Add(new {ip_cidr=new[]{"169.254.0.0/16","224.0.0.0/4","255.255.255.255/32","fe80::/10","ff00::/8"},action="route",outbound="direct"});
        }
        route.Add(new {action="sniff",sniffer=new[]{"tls","http","quic"},timeout="350ms"});
        dnsRules.Add(new {domain_suffix=new[]{"local","lan","home.arpa","in-addr.arpa","ip6.arpa"},action="route",server="system-dns"});
        dnsRules.Add(new {domain_regex=new[]{@"^[^.]+\.?$"}, action="route",server="system-dns"});
        void DnsChoice(string[]? names, Route choice)
        {
            var rule = new Dictionary<string,object>();
            if(names!=null) rule["domain_suffix"]=names;
            if(choice==Route.Vpn && !configured) rule["action"]="reject";
            else
            {
                rule["action"]="route";
                rule["server"]=choice==Route.Vpn?"vpn-doh":choice==Route.Dpi?"plain-doh":"system-dns";
                if (choice==Route.Vpn && vpn is {HasV6:false}) rule["strategy"]="ipv4_only";
            }
            dnsRules.Add(rule);
        }

        void Emit(string? field,string[] targets,Route mode)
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
            switch(mode)
            {
                case Route.Direct: Output(Match(),"direct");break;
                case Route.Dpi:
                    // HTTP/3 can't be handled by the TCP sidecar. Prompt a TCP retry only for matching sites.
                    Output(Match("udp",[443]),"reject");
                    Output(Match("tcp",[80,443]),"dpi");
                    Output(Match(),"direct");
                    break;
                case Route.Vpn:
                    if(vpn!=null && !vpn.HasV6)
                    {
                        var v6=Match();v6["ip_version"]=6;Output(v6,"reject");
                    }
                    Output(Match(),configured?"vpn":"reject");
                    break;
            }
        }
        // A more specific domain always takes priority. A process rule covers the rest of that program.
        foreach(var group in p.Domains().GroupBy(x=>(x.Domain.Length,x.Rule.Mode)))
        {
            var domains=group.Select(x=>x.Domain).ToArray();
            Emit("domain_suffix",domains,group.Key.Mode);
            DnsChoice(domains,group.Key.Mode);
        }
        foreach(var group in p.Rules.Where(r=>r.Addresses.Length>0).GroupBy(r=>r.Mode))
            Emit("ip_cidr",group.SelectMany(r=>r.Addresses).Select(a=>a+(a.Contains(':')?"/128":"/32")).ToArray(),group.Key);
        foreach(var group in p.Rules.Where(r=>r.Apps.Length>0).GroupBy(r=>r.Mode))
            Emit("process_path_regex",group.SelectMany(r=>r.Apps)
                .Select(s=>@"(?i)(^|[\\/])"+Regex.Escape(s).Replace(@"\ "," ")+"$").ToArray(),group.Key);
        Emit(null,[],p.Default);
        DnsChoice(null,p.Default);
        object input = proxyOnlyPort==0
            ? new {type="tun",tag="moon-in",interface_name="Moonlithe",address=new[]{"172.28.252.1/30","fd73:4d4c:1111::1/126"},
                mtu=1380,stack="mixed",auto_route=true,strict_route=true,dns_mode="hijack"}
            : new {type="mixed",tag="test-in",listen="127.0.0.1",listen_port=proxyOnlyPort};
        return JsonSerializer.Serialize(new {
            log=new {level="info",timestamp=false},
            dns=new {servers,rules=dnsRules,reverse_mapping=true,final="system-dns"},
            inbounds=new[]{input},outbounds=outputs,endpoints,
            route=new {auto_detect_interface=proxyOnlyPort==0,default_domain_resolver="plain-doh",rules=route,final="direct"}
        });
    }
}
