using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using System.Linq;
using System.IO;

sealed class Gate : IDisposable {
    IntPtr engine;
    [StructLayout(LayoutKind.Explicit,Size=72)]
    struct Session { [FieldOffset(32)] public uint flags; }
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Condition {
        [FieldOffset(0)] public Guid key;
        [FieldOffset(16)] public int match;
        [FieldOffset(24)] public int type;
        [FieldOffset(32)] public IntPtr value;
    }
    // Native FWPM_FILTER0 on Windows x64. Empty weight lets BFE assign the weight.
    [StructLayout(LayoutKind.Explicit,Size=200)]
    struct Filter {
        [FieldOffset(16)] public IntPtr name;
        [FieldOffset(64)] public Guid layer;
        [FieldOffset(80)] public Guid sub;
        [FieldOffset(112)] public uint count;
        [FieldOffset(120)] public IntPtr conditions;
        [FieldOffset(128)] public uint action;
    }
    const string dll="fwpuclnt.dll";
    [DllImport(dll)] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,ref Session session,out IntPtr handle);
    [DllImport(dll)] static extern uint FwpmEngineClose0(IntPtr h);
    [DllImport(dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr id);
    [DllImport(dll)] static extern void FwpmFreeMemory0(ref IntPtr ptr);
    [DllImport(dll)] static extern uint FwpmFilterAdd0(IntPtr h,ref Filter f,IntPtr sd,out ulong id);
    [DllImport(dll)] static extern uint FwpmTransactionBegin0(IntPtr h,uint flags);
    [DllImport(dll)] static extern uint FwpmTransactionCommit0(IntPtr h);
    static void Check(uint code){if(code!=0)throw new Exception("Windows 筛选平台返回 0x"+code.ToString("X8"));}
    public int Count;
    public Gate(IEnumerable<string> paths,IPAddress[] ips,bool blockV6=false,bool prefer=false,IPEndPoint[] exact=null,IPEndPoint[] udp=null,IPEndPoint[] tcp=null,bool reauthorize=false){
        if(IntPtr.Size!=8 || ips.Length>320)throw new Exception("系统架构或节点数不支持");
        var s=new Session{flags=1}; // FWPM_SESSION_FLAG_DYNAMIC
        IntPtr name=Marshal.StringToHGlobalUni("IPv6Tool 临时下载规则"),buf=Marshal.AllocHGlobal(200);
        try{
            Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,ref s,out engine));
            Check(FwpmTransactionBegin0(engine,0));
            var f=new Filter{name=name,layer=new Guid(blockV6?"4a72393b-319f-44bc-84c3-ba54dcb3b6b4":"c38d57d1-05a7-4c33-904f-7fbceee60e82"),sub=new Guid("eebecc03-ced4-4380-819a-2734397b2b74"),count=prefer?5u:2u,conditions=buf,action=0x1001};
            foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
                if(!File.Exists(path))throw new Exception("文件已移动，请重新选择程序");
                IntPtr id;
                Check(FwpmGetAppIdFromFileName0(path,out id));
                try{
                    Marshal.StructureToPtr(new Condition{key=new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971"),type=12,value=id},buf,false);
                    for(int index=0;index<ips.Length;index++){var ip=ips[index];
                        Condition c;
                        if(ip==null)c=new Condition{key=new Guid("632ce23b-5167-435c-86d7-e903684aa80c"),match=8,type=3,value=new IntPtr(1)};
                        else c=new Condition{key=new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045"),type=3,value=new IntPtr((long)BitConverter.ToUInt32(ip.GetAddressBytes().Reverse().ToArray(),0))};
                        Marshal.StructureToPtr(c,buf+40,false);
                        if(prefer){
                            Marshal.StructureToPtr(new Condition{key=new Guid("632ce23b-5167-435c-86d7-e903684aa80c"),match=8,type=3,value=new IntPtr(reauthorize?1:5)},buf+80,false);
                            bool hasUdp=udp!=null&&exact!=null&&Array.IndexOf(udp,exact[index])>=0;
                            bool hasTcp=tcp==null||exact==null||Array.IndexOf(tcp,exact[index])>=0;
                            foreach(int protocol in hasUdp?(hasTcp?new[]{6,17}:new[]{17}):new[]{6}){
                            Marshal.StructureToPtr(new Condition{key=new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7"),type=1,value=new IntPtr(protocol)},buf+160,false);
                            foreach(int port in exact==null?new[]{80,443}:new[]{exact[index].Port}){
                                Marshal.StructureToPtr(new Condition{key=new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b"),type=2,value=new IntPtr(port)},buf+120,false);
                                ulong fid;Check(FwpmFilterAdd0(engine,ref f,IntPtr.Zero,out fid));Count++;
                            }}
                            continue;
                        }
                        ulong n; Check(FwpmFilterAdd0(engine,ref f,IntPtr.Zero,out n));Count++;
                    }
                }finally{FwpmFreeMemory0(ref id);}
            }
            if(Count==0)throw new Exception("未找到可用的规则目标");
            Check(FwpmTransactionCommit0(engine));
        }catch{Dispose();throw;}
        finally{Marshal.FreeHGlobal(name);Marshal.FreeHGlobal(buf);}
    }
    System.Threading.Timer lease;
    public bool Renew(){
        lock(this){
            if(engine==IntPtr.Zero)return false;
            if(lease==null)lease=new System.Threading.Timer(o=>{try{Dispose();}catch{}},null,6000,-1);
            else lease.Change(6000,-1);
            return true;
        }
    }
    public void Dispose(){lock(this){if(engine!=IntPtr.Zero){Check(FwpmEngineClose0(engine));engine=IntPtr.Zero;}if(lease!=null){lease.Dispose();lease=null;}}}
}
