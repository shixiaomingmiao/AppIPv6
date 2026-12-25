using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;

// ETW data is kept in memory only for the selected executable.
sealed class Preference {
    sealed class Answers{
        public Dictionary<IPAddress,long> ips=new Dictionary<IPAddress,long>();
    }
    Dictionary<string,Answers> names=new Dictionary<string,Answers>(StringComparer.OrdinalIgnoreCase);
    Dictionary<IPAddress,long> received=new Dictionary<IPAddress,long>();
    public void Observe(string host,string result,long now){
        if(host.Length==0||host.Length>255)return;
        Answers a;
        if(!names.TryGetValue(host,out a)){
            if(names.Count>=256)return;
            names[host]=a=new Answers();
        }
        foreach(var token in result.Split(new[]{';',' ',',','\t'},StringSplitOptions.RemoveEmptyEntries)){
            IPAddress ip;if(!IPAddress.TryParse(token,out ip))continue;
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            var b=ip.GetAddressBytes();
            if(b.Length==4){
                if(b[0]==0||b[0]==10||b[0]==127||b[0]>=224||(b[0]==169&&b[1]==254)||(b[0]==192&&b[1]==168)||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==100&&b[1]>=64&&b[1]<128)||(b[0]==198&&(b[1]==18||b[1]==19)))continue;
            }else if((b[0]&224)!=32)continue;
            if(a.ips.Count<32||a.ips.ContainsKey(ip))a.ips[ip]=now;
        }
    }
    public void Record(IPAddress ip,long now){if(received.Count<1024||received.ContainsKey(ip))received[ip]=now;}
    public IPAddress[] Candidates(long now){
        var result=new HashSet<IPAddress>();
        foreach(var x in received.Where(p=>now-p.Value>=5000).Select(p=>p.Key).ToArray())received.Remove(x);
        foreach(var pair in names.ToArray()){
            var ips=pair.Value.ips;
            foreach(var x in ips.Where(p=>now-p.Value>=60000).Select(p=>p.Key).ToArray())ips.Remove(x);
            if(ips.Count==0){names.Remove(pair.Key);continue;}
            if(ips.Keys.Any(ip=>received.ContainsKey(ip)))foreach(var ip in ips.Keys)if(ip.GetAddressBytes().Length==4)result.Add(ip);
        }
        return result.OrderBy(ip=>ip.ToString()).Take(64).ToArray();
    }
    public void Decode(IntPtr data,int count,long now){
        int i=0;while(i+2<=count&&Marshal.ReadInt16(data,i)!=0)i+=2;
        if(i<2||i>510||i+20>count||Marshal.ReadInt32(data,i+14)!=0)return;
        int start=i+18,j=start;while(j+2<=count&&Marshal.ReadInt16(data,j)!=0)j+=2;
        if(j>start)Observe(Marshal.PtrToStringUni(data,i/2),Marshal.PtrToStringUni(data+start,(j-start)/2),now);
    }
    public static void Test(){
        var p=new Preference();var ip=IPAddress.Parse("2606:4700:4700::1111");
        p.Observe("dual.test","::ffff:1.1.1.1;198.18.1.1;192.168.1.1;",1);
        p.Observe("dual.test",ip.ToString(),10);p.Observe("v4.test","8.8.8.8;",11);
        if(p.Candidates(15).Length!=0)throw new Exception("unverified");
        p.Record(ip,20);
        if(p.Candidates(21).Single().ToString()!="1.1.1.1"||p.Candidates(5020).Length!=0)throw new Exception("fallback");
    }
}
