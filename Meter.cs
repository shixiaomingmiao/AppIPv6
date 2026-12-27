using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Net;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

class Meter:IDisposable {
    const string A="advapi32.dll";
    [DllImport(A,CharSet=CharSet.Unicode)] static extern uint StartTraceW(out ulong h,string name,IntPtr props);
    [DllImport(A,CharSet=CharSet.Unicode)] static extern uint ControlTraceW(ulong h,string name,IntPtr props,uint code);
    [DllImport(A)] static extern uint EnableTraceEx2(ulong h,ref Guid id,uint code,byte level,ulong any,ulong all,uint timeout,IntPtr opt);
    [DllImport(A)] static extern ulong OpenTraceW(IntPtr file);
    [DllImport(A)] static extern uint ProcessTrace(ref ulong h,uint count,IntPtr start,IntPtr end);
    [DllImport(A)] static extern uint CloseTrace(ulong h);
    delegate void Callback(IntPtr record);
    Callback callback;
    ulong handle,reader=ulong.MaxValue;
    IntPtr props,file,name;
    Thread thread;
    public volatile Dictionary<int,Counter> targets=new Dictionary<int,Counter>();
    public volatile bool listening;
    public static readonly Stopwatch Clock=Stopwatch.StartNew();
    public class Counter {
        public long v4,v6; public Preference pref;
        public Dictionary<IPAddress,long> peers=new Dictionary<IPAddress,long>();
        public int Recent(){
            lock(this){
                long limit=Clock.ElapsedMilliseconds-30000;
                foreach(var k in peers.Where(p=>p.Value<limit).Select(p=>p.Key).ToList())peers.Remove(k);
                return peers.Count;
            }
        }
    }
    static IntPtr Buffer(int n){IntPtr p=Marshal.AllocHGlobal(n);Marshal.Copy(new byte[n],0,p,n);return p;}
    static void Check(uint x){if(x!=0)throw new Exception("ETW "+x);}
    public Meter(){
        if(IntPtr.Size!=8)throw new NotSupportedException();
        string title=Process.GetCurrentProcess().ProcessName+"-"+Process.GetCurrentProcess().Id;
        props=Buffer(1152);file=Buffer(512);name=Marshal.StringToHGlobalUni(title);
        try{
            // EVENT_TRACE_PROPERTIES, x64. Real time only, no ETL on disk.
            Marshal.WriteInt32(props,0,1152);Marshal.WriteInt32(props,40,1);Marshal.WriteInt32(props,44,0x20000);
            Marshal.WriteInt32(props,48,64);Marshal.WriteInt32(props,52,8);Marshal.WriteInt32(props,56,64);
            Marshal.WriteInt32(props,64,0x100);Marshal.WriteInt32(props,68,1);Marshal.WriteInt32(props,116,120);
            ulong session;Check(StartTraceW(out session,title,props));handle=session;
            Guid id=new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");
            Check(EnableTraceEx2(handle,ref id,1,5,0x30,0,0,IntPtr.Zero));
            callback=Receive;
            Marshal.WriteIntPtr(file,8,name);Marshal.WriteInt32(file,28,0x10000100);
            Marshal.WriteIntPtr(file,424,Marshal.GetFunctionPointerForDelegate(callback));
            reader=OpenTraceW(file);if(reader==ulong.MaxValue)throw new Exception("OpenTrace");
            listening=true;
            thread=new Thread(()=>{ulong r=reader;ProcessTrace(ref r,1,IntPtr.Zero,IntPtr.Zero);listening=false;});
            thread.IsBackground=true;thread.Start();
        }catch{Dispose();throw;}
    }
    bool dnsOn;
    public void Dns(bool enable){
        if(enable==dnsOn)return;
        Guid id=new Guid("1c95126e-7eea-49a9-a3fe-a378b03ddb4d");
        Check(EnableTraceEx2(handle,ref id,enable?1u:0u,5,0,0,0,IntPtr.Zero));dnsOn=enable;
    }
    void Receive(IntPtr e){
        try{
            int code=Marshal.ReadInt16(e,40);
            if(Marshal.ReadInt32(e,24)==0x1c95126e){
                Counter dst;
                if(code==3008&&targets.TryGetValue(Marshal.ReadInt32(e,12),out dst))
                    lock(dst)if(dst.pref!=null)dst.pref.Decode(Marshal.ReadIntPtr(e,96),Marshal.ReadInt16(e,86),Clock.ElapsedMilliseconds);
                return;
            }
            bool ipv6=code==26||code==27||code==58||code==59;
            if(!ipv6&&code!=10&&code!=11&&code!=42&&code!=43)return;
            int len=ipv6?16:4;
            if(Marshal.ReadInt16(e,86)<8+len*2)return;
            IntPtr data=Marshal.ReadIntPtr(e,96);
            Counter c;if(!targets.TryGetValue(Marshal.ReadInt32(data),out c))return;
            int bytes=Marshal.ReadInt32(data,4);if(bytes<=0)return;
            byte[] address=new byte[len];Marshal.Copy(data+8+((code&1)==1?len:0),address,0,len);
            IPAddress remote=new IPAddress(address);
            if(remote.IsIPv4MappedToIPv6){remote=remote.MapToIPv4();ipv6=false;}
            if(IPAddress.IsLoopback(remote))return;
            lock(c){
                if(c.pref!=null&&(code==11||code==27||code==43||code==59)&&Marshal.ReadInt16(e,86)>=12+2*len){
                    int port=(ushort)IPAddress.NetworkToHostOrder(Marshal.ReadInt16(data,10+2*len));
                    if(port==443||(port==80&&code<42)||(Preference.policy.force&&!ipv6&&port>0))c.pref.Record(remote,port,bytes,Clock.ElapsedMilliseconds,code>=42);
                }
                if(ipv6)c.v6+=bytes;else c.v4+=bytes;c.peers[remote]=Clock.ElapsedMilliseconds;}
        }catch{}
    }
    public void Dispose(){
        if(handle!=0){ControlTraceW(handle,null,props,1);handle=0;}
        if(reader!=ulong.MaxValue){CloseTrace(reader);reader=ulong.MaxValue;}
        if(thread!=null&&!thread.Join(2500))return;
        foreach(var p in new[]{name,file,props})if(p!=IntPtr.Zero)Marshal.FreeHGlobal(p);
        name=file=props=IntPtr.Zero;GC.KeepAlive(callback);
    }
}
