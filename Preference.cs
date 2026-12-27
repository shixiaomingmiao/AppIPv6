using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.IO;

// All addresses, node rates, and short-lived learning are per executable, never written to disk.
sealed class Preference{
    public sealed class Policy{
        public bool retry,force;
        public readonly string[] keys={"RetrySeconds","RetryMiB","DownloadSeconds","DownloadKiBps","DownloadMiB"};
        public readonly int[] values={30,16,5,1024,8},min={5,1,1,1,1},max={3600,8192,120,99999,8192};
        public static bool Optional(int i){return i==1||i==3||i==4;}
        public void Load(int i,object raw){
            if(!(raw is int))return;
            int v=(int)raw;
            if((Optional(i)&&v==0)||(v>=min[i]&&v<=max[i]))values[i]=v;
        }
        public bool Same(Policy p){return retry==p.retry&&force==p.force&&values.SequenceEqual(p.values);}
    }
    public static volatile Policy policy=new Policy();
    readonly Policy config=policy;
    // One rolling window per remote endpoint and transport. Keep a hit until reset.
    sealed class Traffic{
        long[] bins;
        long second=-1,sum;
        public bool blocked;
        public long start=-1,last=-1,bytes;
        public void Add(Policy p,long now,int size){
            if(blocked)return;
            if(last<0||now-last>10000){start=now;bytes=0;}
            last=now;bytes+=size;
            if(!p.force)return;
            int width=p.values[2];long sec=now/1000;
            if(bins==null)bins=new long[width];
            for(long i=Math.Max(second+1,sec-width+1);i<=sec;i++){
                sum-=bins[i%width];bins[i%width]=0;
            }
            second=sec;bins[sec%width]+=size;sum+=size;
            blocked=(p.values[3]>0&&sum>=1024L*p.values[3]*width)||
                    (p.values[4]>0&&sum>=p.values[4]*1048576L);
        }
        public bool Due(Policy p,long now){
            return p.retry&&bytes>0&&now-last<=3000&&(now-start>=p.values[0]*1000L||(p.values[1]>0&&bytes>=p.values[1]*1048576L));
        }
        public void Restart(long now){start=now;bytes=0;}
    }
    public IPEndPoint[] HardTcp=new IPEndPoint[0],HardUdp=new IPEndPoint[0];
    readonly HashSet<IPEndPoint> forcedTcp=new HashSet<IPEndPoint>(),forcedUdp=new HashSet<IPEndPoint>();
    sealed class Flow{
        public long last=-1,total,start,second=-1,rate;
        readonly long[] bins=new long[6];
        public void Add(long now,int bytes){
            if(last<0||now-last>30000){start=now;total=0;Array.Clear(bins,0,6);}
            long s=now/1000;
            for(long i=Math.Max(s-5,second+1);i<=s;i++)bins[i%6]=0;
            second=s;bins[s%6]+=bytes;total+=bytes;last=now;
        }
        public long Rate(long now){long s=now/1000;rate=second<s-1?0:bins[(s+5)%6];return rate;}
    }
    sealed class Sample{
        public string hint;
        public Traffic stream=new Traffic(),datagram=new Traffic();
        public long pending,tcp=-1,udp=-1;public IPAddress ip;public int port;public Flow rx=new Flow();
        public string reason="普通连接";
    }
    sealed class Trial{
        public long until,cool,started,next;
        public Task<Result> job;public long lastGood=-1;public int failures;public bool confirmed,retrying;public long interruptUntil,retryAfter;

    }
    readonly Dictionary<string,Dictionary<IPAddress,long>> dns=new Dictionary<string,Dictionary<IPAddress,long>>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<IPEndPoint,Sample> flows=new Dictionary<IPEndPoint,Sample>();
    readonly Dictionary<string,Trial> trials=new Dictionary<string,Trial>();
    readonly bool steam;
    static readonly SemaphoreSlim slots=new SemaphoreSlim(3);
    readonly bool dry;
    public Preference(string exe,bool test=false){
        dry=test;
        string n=Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        steam=n=="steam"||n=="steamwebhelper"||n=="steamservice";
    }
    static bool IsSteam(string h){
        return h.EndsWith(".steamcontent.com")||h=="st.dl.eccdnx.com"||h=="dl.steam.clngaa.com"||h=="xz.pphimalayanrt.com";
    }
    public void ImportVideo(List<string[]> rows,long now){
        var shared=rows.ToLookup(r=>r[1],r=>r[0]);
        foreach(var group in rows.GroupBy(row=>row[0])){
            if(!Video(group.Key)||!group.Any(row=>{IPAddress ip;Sample f;return IPAddress.TryParse(row[1],out ip)&&flows.TryGetValue(new IPEndPoint(ip,443),out f)&&f.rx.last>=0&&now-f.rx.last<30000;}))continue;
            foreach(var row in group){
                long ttl=120;
                if(row.Length>2&&!long.TryParse(row[2],out ttl))continue;
                if(ttl<=0)continue;
                long stamp=now-(120-Math.Min(120,ttl))*1000;
                Observe(group.Key,row[1],stamp);
                foreach(var alias in shared[row[1]].Where(x=>x!=group.Key).Take(1))Observe(alias,row[1],stamp);
            }
        }
    }
    public static bool Video(string h){return h.EndsWith(".bilivideo.com")||h.EndsWith(".bilivideo.cn")||h.EndsWith(".bilivideo.net")||h.EndsWith(".googlevideo.com");}
    public IPEndPoint[] Udp=new IPEndPoint[0];
    public string Summary(long now){
        var recent=flows.Values.Where(f=>f.rx.last>=0&&now-f.rx.last<30000).ToList();
        return "DNS域名数="+dns.Count+" UDP443节点="+recent.Count(f=>f.udp>=0&&now-f.udp<30000)+" "+String.Join(" ",recent.GroupBy(f=>f.reason).Select(g=>g.Key+"="+g.Count()));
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
            if(Public(ip)&&(a.Count<32||a.ContainsKey(ip))){long last;if(!a.TryGetValue(ip,out last)||last<now)a[ip]=now;}
        }
    }
    public void Record(IPAddress ip,int port,int bytes,long now,bool udp=false){
        if(!Public(ip)||bytes<=0||port<1||port>65535)return;
        if(port!=443&&(port!=80||udp)&&!(config.force&&ip.AddressFamily==AddressFamily.InterNetwork))return;
        var ep=new IPEndPoint(ip,port);Sample f;
        if(!flows.TryGetValue(ep,out f)){if(flows.Count>=1024)return;flows[ep]=f=new Sample{ip=ip,port=port};}
        if(ip.AddressFamily==AddressFamily.InterNetwork){
            f.pending+=bytes;
            if(config.force||config.retry)(udp?f.datagram:f.stream).Add(config,now,bytes);
        }
        if(udp)f.udp=now;else f.tcp=now;f.rx.Add(now,bytes);
    }
    public void Decode(IntPtr data,int count,long now){
        int i=0;while(i+2<=count&&Marshal.ReadInt16(data,i)!=0)i+=2;
        if(i<2||i>510||i+20>count||Marshal.ReadInt32(data,i+14)!=0)return;
        int start=i+18,j=start;while(j+2<=count&&Marshal.ReadInt16(data,j)!=0)j+=2;
        if(j>start)Observe(Marshal.PtrToStringUni(data,i/2),Marshal.PtrToStringUni(data+start,(j-start)/2),now);
    }
    enum Outcome { Busy, DnsTimeout, DnsError, Changed, NoV6, Timeout, Unreachable, Success, Error }
    sealed class Result {
        public Outcome status;
        public IPAddress ip;
        public Result(Outcome value,IPAddress address=null){status=value;ip=address;}
    }
    static async Task<Result> Check(string host,IPAddress v4,int port){
        if(!await slots.WaitAsync(350).ConfigureAwait(false))return new Result(Outcome.Busy);
        try{
            IPAddress[] addresses;
            try{
                var query=Dns.GetHostAddressesAsync(host);
                if(await Task.WhenAny(query,Task.Delay(2000))!=query)return new Result(Outcome.DnsTimeout);
                addresses=await query;
            }catch(SocketException){return new Result(Outcome.DnsError);}
            if(!addresses.Contains(v4))return new Result(Outcome.Changed);
            var targets=addresses.Where(x=>x.AddressFamily==AddressFamily.InterNetworkV6&&Public(x)).Distinct().Take(2).ToArray();
            if(targets.Length==0)return new Result(Outcome.NoV6);
            bool timeout=false;
            foreach(var ip in targets){
                using(var socket=new TcpClient(AddressFamily.InterNetworkV6)){
                    try{
                        var connect=socket.ConnectAsync(ip,port);
                        if(await Task.WhenAny(connect,Task.Delay(1500))!=connect){timeout=true;continue;}
                        await connect;return new Result(Outcome.Success,ip);
                    }catch(SocketException e){timeout|=e.SocketErrorCode==SocketError.TimedOut;}
                }
            }
            return new Result(timeout?Outcome.Timeout:Outcome.Unreachable);
        }catch(Exception){return new Result(Outcome.Error);}
        finally{slots.Release();}
    }
    readonly Dictionary<string,long> counts=new Dictionary<string,long>();
    void Count(string name,long amount=1){
        long n;counts.TryGetValue(name,out n);counts[name]=n+amount;
    }
    public string Drain(){
        var text=String.Join(" ",counts.OrderBy(x=>x.Key).Select(x=>x.Key+"="+x.Value));
        counts.Clear();return text;
    }
    static void Backoff(Trial t,long now,Outcome status,bool video){
        long delay=status==Outcome.NoV6?60000:status==Outcome.Changed?5000:15000;
        if(t.lastGood>=0&&now-t.lastGood<120000)delay=5000;
        t.cool=now+Math.Min(video?120000L:600000L,delay<<Math.Min(6,t.failures));
        t.failures=Math.Min(7,t.failures+1);
        t.next=t.cool;
    }
    bool TcpReady(Trial t,Sample f,string host,long now,long received,bool video,ref int probes){
        long window=video?30000:5000;
        if(received>=0&&now-received<window){
            t.lastGood=received;t.failures=0;t.cool=t.next=0;t.job=null;
            t.until=received+window;t.confirmed=true;
            return true;
        }
        if(t.until>now)return true;
        if(t.until>0){
            t.until=0;
            if(t.confirmed){Count("TCP空闲释放");t.confirmed=false;}
            else{Backoff(t,now,Outcome.Timeout,video);Count("实际收包超时");}
        }
        bool due=f.stream.Due(config,now)&&now>=t.retryAfter;
        if(due&&t.job==null){t.cool=t.next=0;}
        if(t.cool>now){f.reason="回退双栈 · 冷却";return false;}
        bool recent=f.tcp>=0&&now-f.tcp<=10000;
        if(t.job!=null&&t.job.IsCompleted){
            var r=t.job.Result;t.job=null;
            bool retry=t.retrying;t.retrying=false;
            Count("probe_"+r.status);
            if(r.status==Outcome.Busy){
                if(retry)t.retryAfter=now+1000;
                t.next=now+1000;f.reason="探测繁忙 · 等待重试";return false;
            }
            if(r.status!=Outcome.Success){
                Backoff(t,now,r.status,video);f.reason="IPv6 未验证 · 保留";return false;
            }
            if(!recent||now-t.started>8000){Count("过期结果");return false;}
            Observe(host,f.ip.ToString(),now);
            if(!dns.ContainsKey(host)||!dns[host].ContainsKey(f.ip))return false;
            if(dns[host].Count>=32&&!dns[host].ContainsKey(r.ip))return false;
            dns[host][r.ip]=now;
            if(retry&&now-f.tcp<=3000){t.interruptUntil=now+4000;Count("重试成功");}
            t.until=now+4000;t.confirmed=false;
            return true;
        }
        if(!recent){f.reason="等待新流量";return false;}
        f.reason="等待 IPv6 验证";
        if(!dry&&t.job==null&&now>=t.next&&probes<2){
            probes++;t.started=now;t.retrying=due;
            if(due){f.stream.Restart(now);t.retryAfter=now+5000;Count("主动重试");}
            t.job=Task.Run(()=>Check(host,f.ip,f.port));
        }
        return false;
    }
    public IPEndPoint[] Candidates(long now){
        var selected=new HashSet<IPEndPoint>();
        HashSet<IPEndPoint> hardTcp=new HashSet<IPEndPoint>(),hardUdp=new HashSet<IPEndPoint>();
        foreach(var key in dns.Keys.ToList()){
            var map=dns[key];foreach(var ip in map.Where(p=>now-p.Value>=120000).Select(p=>p.Key).ToList())map.Remove(ip);
            if(map.Count==0)dns.Remove(key);
        }
        foreach(var key in flows.Where(p=>now-p.Value.rx.last>120000).Select(p=>p.Key).ToList())flows.Remove(key);
        foreach(var key in trials.Where(p=>p.Value.job==null&&now>Math.Max(p.Value.started,Math.Max(p.Value.until,Math.Max(p.Value.cool,p.Value.next)))+120000||p.Value.job!=null&&now-p.Value.started>120000).Select(p=>p.Key).ToList())trials.Remove(key);
        // Prepare siblings of a verified IPv6 flow, even before any IPv4 payload arrives.
        foreach(var map in dns.Values){
            foreach(int port in new[]{443,80}){
                if(!map.Keys.Any(ip=>{Sample match;return ip.AddressFamily==AddressFamily.InterNetworkV6&&flows.TryGetValue(new IPEndPoint(ip,port),out match)&&match.rx.last>=0&&now-match.rx.last<4000;}))continue;
                foreach(var ip in map.Keys.Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork)){
                    var ep=new IPEndPoint(ip,port);
                    if(!flows.ContainsKey(ep)&&flows.Count<1024)flows[ep]=new Sample{ip=ip,port=port};
                }
            }
        }
        var byIp=dns.SelectMany(pair=>pair.Value.Keys.Select(ip=>new{ip,pair.Key})).ToLookup(x=>x.ip,x=>x.Key);
        var udpRules=new HashSet<IPEndPoint>();int probes=0;
        foreach(var pair in flows){
            Sample f=pair.Value;var hosts=byIp[f.ip].ToArray();
            if(f.ip.AddressFamily==AddressFamily.InterNetwork&&f.pending>0){
                Count(hosts.Length==0?"未匹配IPv4_B":hosts.Length>1?"共享IPv4_B":"已匹配IPv4_B",f.pending);
                f.pending=0;
            }
            if(f.stream.blocked||f.datagram.blocked){
                if(f.stream.blocked&&forcedTcp.Count<128&&forcedTcp.Add(pair.Key))Count("强制TCP");
                if(f.datagram.blocked&&forcedUdp.Count<128&&forcedUdp.Add(pair.Key))Count("强制UDP");
                f.reason=(f.stream.blocked&&!forcedTcp.Contains(pair.Key)||f.datagram.blocked&&!forcedUdp.Contains(pair.Key))?"强制规则已满":"下载 · 强制 IPv6";
                continue;
            }
            if(f.port!=80&&f.port!=443){f.reason="下载监测";continue;}
            // A stale name is only a probe hint. Check re-resolves it and verifies the original A record.
            if(config.retry&&f.ip.AddressFamily==AddressFamily.InterNetwork){
                if(hosts.Length>1||f.tcp<0||now-f.tcp>10000)f.hint=null;
                else if(hosts.Length==1)f.hint=hosts[0];
                if(hosts.Length==0&&f.hint!=null){
                    Trial pending;
                    if(f.stream.Due(config,now)||(trials.TryGetValue(f.hint+"|"+pair.Key,out pending)&&pending.job!=null)){
                        hosts=new[]{f.hint};
                    }
                }
            }
            if(hosts.Length!=1){f.reason=hosts.Length==0?"未匹配域名":"共享 IP · 保留";continue;}
            string host=hosts[0];
            if(Protected(host)||(steam&&!IsSteam(host))){f.reason="受保护 · 保留";continue;}
            if(f.ip.AddressFamily==AddressFamily.InterNetworkV6){f.reason="IPv6 直连";continue;}
            if(selected.Count+udpRules.Count>=32){f.reason="达到节点上限";continue;}
            bool video=Video(host)&&f.port==443;
            long tcp6=-1,udp6=-1;
            if(byIp[f.ip].Any())foreach(var ip in dns[host].Keys.Where(x=>x.AddressFamily==AddressFamily.InterNetworkV6)){
                Sample other;
                if(!flows.TryGetValue(new IPEndPoint(ip,f.port),out other)||byIp[ip].Count()!=1)continue;
                tcp6=Math.Max(tcp6,other.tcp);udp6=Math.Max(udp6,other.udp);
            }
            bool udp=f.port==443&&udp6>=0&&now-udp6<(video?30000:5000);

            Trial t;string key=host+"|"+pair.Key;
            if(!trials.TryGetValue(key,out t)){
                if(trials.Count>=1024){f.reason="等待空闲位置";continue;}
                trials[key]=t=new Trial();
            }
            if(udp)udpRules.Add(pair.Key);
            if(!byIp[f.ip].Any()&&t.job==null){t.until=0;t.interruptUntil=0;}
            if(t.confirmed&&tcp6<0){t.until=0;t.confirmed=false;}
            if(t.job!=null&&t.job.IsCompleted&&t.job.Result.ip!=null&&byIp[t.job.Result.ip].Any(h=>h!=host)){
                Count("共享结果跳过");t.job=null;t.next=now+10000;
            }
            if(selected.Count+udpRules.Count>=32){f.reason="UDP · 优先 IPv6";continue;}
            bool tcp=TcpReady(t,f,host,now,tcp6,video,ref probes);
            if(tcp)selected.Add(pair.Key);
            if(tcp&&f.stream.Due(config,now)&&tcp6>=0&&now-tcp6<4000&&now>=t.retryAfter){
                t.interruptUntil=now+4000;t.retryAfter=now+5000;f.stream.Restart(now);
            }
            if(tcp&&t.interruptUntil>now)hardTcp.Add(pair.Key);
            if(udp&&f.datagram.Due(config,now)&&now-udp6<4000){
                f.datagram.Restart(now);hardUdp.Add(pair.Key);
            }
            if(udp||tcp)f.reason=(tcp&&udp?"TCP + UDP":tcp?"TCP":"UDP")+" · 优先 IPv6";
            else if(f.udp>=0&&f.tcp<0)f.reason="UDP 未验证 · 保留";
        }
        HardTcp=forcedTcp.Union(hardTcp).OrderBy(x=>x.ToString()).ToArray();
        HardUdp=forcedUdp.Union(hardUdp).OrderBy(x=>x.ToString()).ToArray();
        Udp=udpRules.OrderBy(x=>x.ToString()).ToArray();
        return selected.OrderBy(x=>x.ToString()).ToArray();
    }
    public IEnumerable<string[]> Details(long now){
        foreach(var f in flows.Values.Where(x=>x.rx.last>=0&&now-x.rx.last<30000)){
            var host=dns.Where(p=>p.Value.ContainsKey(f.ip)).Select(p=>p.Key).FirstOrDefault();
            yield return new[]{host??"—",new IPEndPoint(f.ip,f.port).ToString(),f.reason,f.rx.Rate(now).ToString(),f.rx.total.ToString()};
        }
    }

    public static void Test(){
        var ip4=IPAddress.Parse("1.1.1.1");var ip6=IPAddress.Parse("2606:4700:4700::1111");
        string answer=ip4+";"+ip6;
        var p=new Preference("steam.exe",true);
        p.Observe("cmp1.example.steamserver.net",answer,1);
        p.Record(ip4,443,25<<20,10);p.Record(ip6,443,1000,10);
        if(p.Candidates(15).Length!=0)throw new Exception("Steam CM");
        p=new Preference("steam.exe",true);
        p.Observe("st.dl.eccdnx.com",answer,1);p.Record(ip4,80,1200,10);

        if(p.Candidates(11).Length!=0)throw new Exception("unverified");
        p.Record(ip6,80,1200,12);
        if(p.Candidates(13).Single().Port!=80)throw new Exception("known CDN");
        p.Record(ip6,80,200,3000);p.Candidates(3001);
        if(p.Candidates(8100).Length!=0)throw new Exception("expired");
        p.Record(ip4,80,7000,8200);p.Record(ip6,80,8000,8201);
        if(p.Candidates(8202).Length!=1)throw new Exception("passive recovery");
        p=new Preference("browser.exe",true);
        p.Observe("media.example.org",answer,0);p.Record(ip6,443,100,3500);
        if(p.Candidates(3500).Length!=1)throw new Exception("preference before IPv4");
        p.Record(ip4,443,1,3501);
        if(p.Candidates(3502).Length!=1)throw new Exception("one byte");
        p=new Preference("browser.exe",true);
        p.Observe("large.example.org",answer,1);p.Record(ip4,443,20<<20,20);p.Record(ip6,443,100,21);
        if(p.Candidates(22).Length!=1)throw new Exception("total");
        p.Observe("login.example.org",answer,23);
        if(p.Candidates(24).Length!=0)throw new Exception("shared IP");
        p=new Preference("msedge.exe",true);

        p.Record(ip4,443,2048,10,true);
        p.ImportVideo(new List<string[]>{new[]{"cdn.bilivideo.com",ip4.ToString()},new[]{"cdn.bilivideo.com",ip6.ToString()}},10);
        if(p.Candidates(11).Length!=0)throw new Exception("UDP unverified");
        p.Record(ip6,443,4096,20,true);
        if(p.Candidates(21).Length!=0||p.Udp.Length!=1||p.Candidates(18000).Length!=0||p.Udp.Length!=1)throw new Exception("video gap");
        if(p.Candidates(30021).Length!=0||p.Udp.Length!=0)throw new Exception("video fallback");
        p=new Preference("browser.exe",true);
        p.Record(ip4,443,123,0);p.Candidates(1);
        if(!p.Drain().Contains("未匹配IPv4_B=123")||p.Drain()!="")throw new Exception("anonymous counters");
        p.Observe("cdn.example.org",answer,2);p.Candidates(3);
        var trial=p.trials.Values.Single();
        int reserved=0;
        try{
            while(slots.Wait(0))reserved++;
            if(reserved!=3)throw new Exception("slot accounting");
            trial.job=Check("busy.invalid",ip4,443);
            if(!trial.job.Wait(2500)||trial.job.Result.status!=Outcome.Busy)throw new Exception("busy classification");
        }finally{slots.Release(reserved);}
        p.Candidates(4);
        if(trial.next!=1004||trial.cool!=0||trial.failures!=0)throw new Exception("busy backoff");
        trial.job=Task.FromResult(new Result(Outcome.DnsTimeout));p.Candidates(1005);
        if(trial.cool!=16005||trial.failures!=1)throw new Exception("dns backoff");
        p.Record(ip6,443,1,1006);
        if(p.Candidates(1007).Length!=1||trial.failures!=0)throw new Exception("passive proof");
        p.Observe("shared.example.org",ip6.ToString(),1008);
        if(p.Candidates(1009).Length!=0)throw new Exception("shared v6");
        var retry=new Trial();
        for(int i=0;i<12;i++)Backoff(retry,1000,Outcome.NoV6,false);
        if(retry.cool!=601000)throw new Exception("backoff cap");
        p=new Preference("msedge.exe",true);
        p.Record(ip4,443,1,0,true);p.Record(ip6,443,1,0,true);
        p.ImportVideo(new List<string[]>{new[]{"a.bilivideo.com",ip4.ToString(),"2"},new[]{"a.bilivideo.com",ip6.ToString(),"2"}},0);
        p.Candidates(1000);if(p.Udp.Length!=1)throw new Exception("cache hit");
        p.Candidates(2000);if(p.Udp.Length!=0)throw new Exception("cache TTL");
        p.Observe("alias.example.org",ip4.ToString(),2001);
        p.ImportVideo(new List<string[]>{new[]{"a.bilivideo.com",ip4.ToString()},new[]{"a.bilivideo.com",ip6.ToString()}},2002);
        p.Candidates(2003);if(p.Udp.Length!=0)throw new Exception("ambiguous CDN");
        p=new Preference("browser.exe",true);
        p.Observe("assets.example.org",answer,0);p.Record(ip4,443,1,0);p.Candidates(1);
        trial=p.trials.Values.Single();trial.job=Task.FromResult(new Result(Outcome.Success,ip6));
        if(p.Candidates(100).Length!=1||p.Candidates(4100).Length!=0||trial.cool<=4100)throw new Exception("no data fallback");
        var original=policy;
        try{
            policy=new Policy{force=true};
            p=new Preference("test.exe",true);
            p.Record(ip4,443,3<<20,0);p.Record(ip4,443,3<<20,1,true);
            p.Record(ip6,443,9<<20,2);p.Record(IPAddress.Loopback,443,9<<20,2);p.Candidates(3);
            if(p.HardTcp.Length+p.HardUdp.Length!=0)throw new Exception("transport isolation");
            p.Record(ip4,443,2<<20,5000);p.Candidates(5001);
            if(p.HardTcp.Length!=0)throw new Exception("rolling expiry");
            p.Record(ip4,443,3<<20,5100);p.Record(ip4,8080,6<<20,5101,true);p.Candidates(5102);
            if(p.HardTcp.Single().Port!=443||p.HardUdp.Single().Port!=8080)throw new Exception("force by speed");
            p.Candidates(130000);if(p.HardTcp.Length!=1)throw new Exception("force reset too early");
            policy=new Policy{force=true};policy.values[4]=1;
            p=new Preference("test.exe",true);p.Record(ip4,443,1<<20,0,true);p.Candidates(1);
            if(p.HardUdp.Length!=1||p.HardTcp.Length!=0)throw new Exception("force by volume");
            policy=new Policy{retry=true};
            p=new Preference("test.exe",true);p.Observe("assets.example.org",answer,0);
            p.Record(ip4,443,1,1);p.Candidates(2);trial=p.trials.Values.Single();trial.cool=600000;
            p.Record(ip4,443,16<<20,1000);p.Candidates(1001);
            if(trial.cool!=0||p.HardTcp.Length!=0)throw new Exception("retry threshold");
            trial.started=1001;trial.retrying=true;trial.job=Task.FromResult(new Result(Outcome.Success,ip6));
            p.Candidates(1100);if(p.HardTcp.Length!=1)throw new Exception("retry verified");
            p.Candidates(5100);if(p.HardTcp.Length!=0)throw new Exception("retry release");
            policy.values[0]=180;
            p=new Preference("test.exe",true);p.Observe("assets.example.org",answer,0);
            for(int i=0;i<=180;i+=5){p.Record(ip4,443,100,i*1000);p.Candidates(i*1000);}
            trial=p.trials.Values.Single();trial.started=180000;trial.retrying=true;
            trial.job=Task.FromResult(new Result(Outcome.Success,ip6));p.Candidates(180001);
            if(p.HardTcp.Length!=1)throw new Exception("long transfer recheck");
            policy.values[0]=30;
            var optional=new Policy{force=true,retry=true};
            optional.Load(1,null);if(optional.values[1]!=16)throw new Exception("missing default");
            foreach(int i in new[]{1,3,4})optional.Load(i,0);
            var blank=new Traffic();blank.Add(optional,0,100<<20);
            if(blank.blocked||blank.Due(optional,0))throw new Exception("blank thresholds");
            optional.Load(3,1024);
            var speed=new Traffic();speed.Add(optional,0,5<<20);
            if(!speed.blocked)throw new Exception("speed alone");
            optional.Load(3,0);optional.Load(4,10);
            var volume=new Traffic();volume.Add(optional,0,6<<20);
            if(volume.blocked)throw new Exception("disabled speed");
            volume.Add(optional,1,4<<20);
            if(!volume.blocked)throw new Exception("volume alone");
            policy.Load(1,0);
            var traffic=new Traffic();
            for(int i=0;i<=30;i++)traffic.Add(policy,i*1000,1);
            if(!traffic.Due(policy,30000))throw new Exception("retry clock");
            traffic.Restart(30000);if(traffic.Due(policy,30001))throw new Exception("retry reset");
        }finally{policy=original;}
    }
}
