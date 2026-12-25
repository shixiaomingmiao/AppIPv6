using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.IO;

// All addresses, rates, and short-lived learning are per executable, never written to disk.
sealed class Preference{
    internal sealed class History{
        internal readonly Dictionary<string,long> until=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        public void Learn(string key,long now){
            if(until.Count>=256&&!until.ContainsKey(key))until.Remove(until.OrderBy(p=>p.Value).First().Key);
            until[key]=now+86400000;
        }
        public bool Has(string key,long now){long expire;return until.TryGetValue(key,out expire)&&expire>now;}
    }
    sealed class Flow{
        public long last=-1,total,start,second=-1,rate;
        readonly long[] bins=new long[6];
        public void Add(long now,int bytes){
            if(last<0||now-last>30000){start=now;total=0;Array.Clear(bins,0,6);}
            long s=now/1000;
            for(long i=Math.Max(s-5,second+1);i<=s;i++)bins[i%6]=0;
            second=s;bins[s%6]+=bytes;total+=bytes;last=now;
        }
        public bool Large(long now){
            if(last<0||now-last>3000)return false;
            if(total>=20L*1024*1024)return true;
            long s=now/1000;
            if(now-start<5000||s-second>1)return false;
            for(int i=1;i<=5;i++)if(bins[(s-i)%6]<1048576)return false;
            return true;
        }
        public long Rate(long now){long s=now/1000;rate=second<s-1?0:bins[(s+5)%6];return rate;}
    }
    sealed class Sample{
        public IPAddress ip;public int port;public Flow rx=new Flow();
        public string reason="普通连接";
    }
    sealed class Trial{
        public long until,cool,started,next;
        public Task<IPAddress> job;

    }
    readonly Dictionary<string,Dictionary<IPAddress,long>> dns=new Dictionary<string,Dictionary<IPAddress,long>>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<IPEndPoint,Sample> flows=new Dictionary<IPEndPoint,Sample>();
    readonly Dictionary<string,Trial> trials=new Dictionary<string,Trial>();
    readonly History history;
    readonly bool steam;
    static readonly SemaphoreSlim slots=new SemaphoreSlim(3);
    readonly bool dry;
    public Preference(string exe,History h,bool test=false){
        history=h;dry=test;
        string n=Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        steam=n=="steam"||n=="steamwebhelper"||n=="steamservice";
    }
    static bool IsSteam(string h){
        return h.EndsWith(".steamcontent.com")||h=="st.dl.eccdnx.com"||h=="dl.steam.clngaa.com"||h=="xz.pphimalayanrt.com";
    }
    static bool Known(string h){
        return IsSteam(h)||h=="autopatchcn.yuanshen.com"||h=="autopatchcn.bhsr.com"||h=="autopatchcn.bh3.com"||h=="autopatchcn.juequling.com"
            ||h.EndsWith(".bilivideo.com")||h.EndsWith(".bilivideo.cn")||h.EndsWith(".googlevideo.com")||h.EndsWith(".download.windowsupdate.com")||h.EndsWith(".delivery.mp.microsoft.com")
            ||h=="download.epicgames.com"||h=="epicgames-download1.akamaized.net"||h.EndsWith(".baidupcs.com");
    }
    static bool Protected(string h){
        return h.EndsWith(".steamserver.net")||h.EndsWith(".steampowered.com")||h=="steamcommunity.com"||h.EndsWith(".steamcommunity.com")||
            h.Split('.', '-').Any(x=>new[]{"login","auth","account","accounts","oauth","sso","passport","api","payment","pay","token","heartbeat","chat"}.Contains(x));
    }
    static bool Public(IPAddress ip){
        var b=ip.GetAddressBytes();
        if(b.Length==16)return (b[0]&224)==32&&!(b[0]==32&&b[1]==1&&b[2]==13&&b[3]==184);
        return b[0]!=0&&b[0]!=10&&b[0]!=127&&b[0]<224&&!(b[0]==169&&b[1]==254)&&!(b[0]==172&&b[1]>=16&&b[1]<=31)&&!(b[0]==192&&b[1]==168)&&!(b[0]==100&&b[1]>=64&&b[1]<128)&&!(b[0]==198&&(b[1]==18||b[1]==19));
    }
    public void Observe(string host,string result,long now){
        host=host.TrimEnd('.').ToLowerInvariant();
        if(!host.Contains(".")||Uri.CheckHostName(host)!=UriHostNameType.Dns)return;
        Dictionary<IPAddress,long> a;
        if(!dns.TryGetValue(host,out a)){if(dns.Count>=384)return;dns[host]=a=new Dictionary<IPAddress,long>();}
        foreach(var token in result.Split(new[]{';',' ',',','\t'},StringSplitOptions.RemoveEmptyEntries)){
            IPAddress ip;if(!IPAddress.TryParse(token,out ip))continue;
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(Public(ip)&&(a.Count<32||a.ContainsKey(ip)))a[ip]=now;
        }
    }
    public void Record(IPAddress ip,int port,int bytes,long now){
        if(!Public(ip)||bytes<=0||(port!=80&&port!=443))return;
        var ep=new IPEndPoint(ip,port);Sample f;
        if(!flows.TryGetValue(ep,out f)){if(flows.Count>=1024)return;flows[ep]=f=new Sample{ip=ip,port=port};}
        f.rx.Add(now,bytes);
    }
    public void Decode(IntPtr data,int count,long now){
        int i=0;while(i+2<=count&&Marshal.ReadInt16(data,i)!=0)i+=2;
        if(i<2||i>510||i+20>count||Marshal.ReadInt32(data,i+14)!=0)return;
        int start=i+18,j=start;while(j+2<=count&&Marshal.ReadInt16(data,j)!=0)j+=2;
        if(j>start)Observe(Marshal.PtrToStringUni(data,i/2),Marshal.PtrToStringUni(data+start,(j-start)/2),now);
    }
    static async Task<IPAddress> Check(string host,IPAddress v4,int port){
        if(!slots.Wait(0))return null;
        try{
            var query=Dns.GetHostAddressesAsync(host);
            if(await Task.WhenAny(query,Task.Delay(2000))!=query)return null;
            var addresses=await query;
            if(!addresses.Contains(v4))return null;
            foreach(var ip in addresses.Where(x=>x.AddressFamily==AddressFamily.InterNetworkV6&&Public(x)).Take(2)){
                using(var socket=new TcpClient(AddressFamily.InterNetworkV6)){
                    try{
                        var connect=socket.ConnectAsync(ip,port);
                        if(await Task.WhenAny(connect,Task.Delay(1500))==connect){await connect;return ip;}
                    }catch(SocketException){}
                }
            }
        }catch{}finally{slots.Release();}return null;
    }
    public IPEndPoint[] Candidates(long now){
        var selected=new HashSet<IPEndPoint>();
        foreach(var key in dns.Keys.ToList()){
            var map=dns[key];foreach(var ip in map.Where(p=>now-p.Value>=120000).Select(p=>p.Key).ToList())map.Remove(ip);
            if(map.Count==0)dns.Remove(key);
        }
        foreach(var key in flows.Where(p=>now-p.Value.rx.last>120000).Select(p=>p.Key).ToList())flows.Remove(key);
        foreach(var key in trials.Where(p=>now>Math.Max(p.Value.cool,p.Value.next)+120000).Select(p=>p.Key).ToList())trials.Remove(key);
        var byIp=dns.SelectMany(pair=>pair.Value.Keys.Select(ip=>new{ip,pair.Key})).ToLookup(x=>x.ip,x=>x.Key);
        int probes=0;
        foreach(var pair in flows){
            Sample f=pair.Value;var hosts=byIp[f.ip].ToArray();
            if(hosts.Length!=1){f.reason=hosts.Length==0?"未匹配域名":"共享 IP · 保留";continue;}
            string host=hosts[0],key=host+":"+f.port;
            if(Protected(host)||(steam&&!IsSteam(host))){f.reason="受保护 · 保留";continue;}
            bool v6=f.ip.AddressFamily==AddressFamily.InterNetworkV6;
            bool large=f.rx.Large(now);
            if(v6&&large)history.Learn(key,now);
            bool known=Known(host),learned=history.Has(key,now);
            if(v6){f.reason=large?"IPv6 下载":"IPv6 直连";continue;}
            if(!known&&!large&&!learned){f.reason="普通连接";continue;}
            Trial t;
            if(!trials.TryGetValue(key,out t)){if(trials.Count>=384)continue;trials[key]=t=new Trial();}
            if(t.cool>now){f.reason="回退双栈 · 冷却";continue;}
            var addrs=dns[host];
            long received=-1;
            foreach(var ip in addrs.Keys.Where(x=>x.AddressFamily==AddressFamily.InterNetworkV6)){
                Sample other;
                if(flows.TryGetValue(new IPEndPoint(ip,f.port),out other))received=Math.Max(received,other.rx.last);
            }
            if(t.until!=0&&now>=t.until){
                t.until=0;t.cool=now+600000;t.job=null;f.reason="回退双栈 · 冷却";continue;
            }
            if(t.until==0){
                if(now-f.rx.last>5000){f.reason="等待新流量";continue;}
                if(received>=0&&now-received<4000){
                    t.job=null;
                }else{
                    if(t.job!=null&&t.job.IsCompleted){
                        var ip=t.job.Result;t.job=null;
                        if(ip==null){t.cool=now+600000;f.reason="IPv6 未验证 · 保留";continue;}
                        addrs[ip]=now;
                    }else{
                        f.reason="等待 IPv6 验证";
                        if(!dry&&t.job==null&&now>=t.next&&probes<2){probes++;t.next=now+30000;t.job=Task.Run(()=>Check(host,f.ip,f.port));}
                        continue;
                    }
                }
                t.started=now;t.until=now+4000;
            }
            if(received>=t.started&&now-received<4000){
                t.until=received+5000;
                if(large)history.Learn(key,now);
            }
            f.reason=known?"下载节点 · 优先 IPv6":learned?"已学习 · 优先 IPv6":"大流量 · 优先 IPv6";
            if(selected.Count<32)selected.Add(pair.Key);
        }
        return selected.OrderBy(x=>x.ToString()).ToArray();
    }
    public IEnumerable<string[]> Details(long now){
        foreach(var f in flows.Values.Where(x=>now-x.rx.last<30000)){
            var host=dns.Where(p=>p.Value.ContainsKey(f.ip)).Select(p=>p.Key).FirstOrDefault();
            yield return new[]{host??"—",new IPEndPoint(f.ip,f.port).ToString(),f.reason,f.rx.Rate(now).ToString(),f.rx.total.ToString()};
        }
    }

    public static void Test(){
        var ip4=IPAddress.Parse("1.1.1.1");var ip6=IPAddress.Parse("2606:4700:4700::1111");
        var h=new History();string answer=ip4+";"+ip6;
        var p=new Preference("steam.exe",h,true);
        p.Observe("cmp1.example.steamserver.net",answer,1);
        p.Record(ip4,443,25<<20,10);p.Record(ip6,443,1000,10);
        if(p.Candidates(15).Length!=0)throw new Exception("Steam CM");
        p=new Preference("steam.exe",h,true);
        p.Observe("st.dl.eccdnx.com",answer,1);p.Record(ip4,80,1200,10);
        if(p.Candidates(11).Length!=0)throw new Exception("unverified");
        p.Record(ip6,80,1200,12);
        if(p.Candidates(13).Single().Port!=80)throw new Exception("known CDN");
        p.Record(ip6,80,200,3000);p.Candidates(3001);
        if(p.Candidates(8100).Length!=0)throw new Exception("expired");
        p.Record(ip4,80,7000,8200);p.Record(ip6,80,8000,8201);
        if(p.Candidates(8202).Length!=0)throw new Exception("cooldown");
        p=new Preference("browser.exe",h,true);
        p.Observe("media.example.org",answer,0);p.Record(ip6,443,100,3500);
        for(int i=0;i<5;i++)p.Record(ip4,443,1048576,i*1000);
        if(p.Candidates(4999).Length!=0||p.Candidates(5000).Length!=1)throw new Exception("rate");
        p.Record(ip6,443,1048576,5100);p.Candidates(5101);
        if(!h.Has("media.example.org:443",5102))throw new Exception("learn");
        p=new Preference("browser.exe",h,true);
        p.Observe("large.example.org",answer,1);p.Record(ip4,443,20<<20,20);p.Record(ip6,443,100,21);
        if(p.Candidates(22).Length!=1)throw new Exception("total");
        p.Observe("login.example.org",answer,23);
        if(p.Candidates(24).Length!=0)throw new Exception("shared IP");
    }
}
