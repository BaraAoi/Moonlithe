using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace Moonlithe;

internal interface ILeakBlock : IDisposable
{
    bool Active {get;}
    void Engage();
    void Release();
}

// Closes the way out while the tunnel is gone, except this computer and the local network.
// The filters live in a dynamic session: Windows removes them itself when the worker ends for any reason,
// so a crash can never leave the computer without a network.
internal sealed class LeakBlock : ILeakBlock
{
    [StructLayout(LayoutKind.Sequential)] internal struct Display {public IntPtr Name,Description;}
    [StructLayout(LayoutKind.Sequential)] internal struct Blob {public uint Size;public IntPtr Data;}
    [StructLayout(LayoutKind.Sequential)] internal struct Value {public uint Type;public ulong Data;}
    [StructLayout(LayoutKind.Sequential)] internal struct SessionInfo
    {
        public Guid Key;public Display Display;public uint Flags,Wait,ProcessId;public IntPtr Sid,User;public int Kernel;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Sublayer
    {
        public Guid Key;public Display Display;public uint Flags;public IntPtr Provider;public Blob ProviderData;public ushort Weight;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Condition {public Guid Field;public uint Match;public Value Value;}
    [StructLayout(LayoutKind.Sequential)] internal struct Verdict {public uint Type;public Guid Filter;}
    [StructLayout(LayoutKind.Sequential)] internal struct Filter
    {
        public Guid Key;public Display Display;public uint Flags;public IntPtr Provider;public Blob ProviderData;
        public Guid Layer,Sublayer;public Value Weight;public uint Count;public IntPtr Conditions;public Verdict Action;
        public ulong Context,ContextHigh;public IntPtr Reserved;public ulong Id;public Value Effective;
    }
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,ref SessionInfo session,out IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine,ref Sublayer layer,IntPtr security);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine,ref Filter filter,IntPtr security,out ulong id);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine,uint flags);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);

    static readonly Guid Connect4=new("c38d57d1-05a7-4c33-904f-7fbceee60e82"),Connect6=new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4"),
        Flags=new("632ce23b-5167-435c-86d7-e903684aa80c"),RemoteAddress=new("b235ae9a-1d64-49b8-a44c-5ff3d9095045"),
        RemotePort=new("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    const uint Block=0x1001,Permit=0x1002,Uint8=1,Uint16=2,Uint32=3,Mask4=0x100,Mask6=0x101,Equal=0,AllSet=6;
    // The local network stays open, as it does while the tunnel works. Its DNS server does not:
    // it would learn the names of the sites.
    static readonly string[] Local=["10.0.0.0/8","172.16.0.0/12","192.168.0.0/16","169.254.0.0/16","224.0.0.0/4","255.255.255.255/32",
        "fc00::/7","fe80::/10","ff00::/8"];
    IntPtr engine;
    public bool Active=>engine!=IntPtr.Zero;

    static void Must(uint code){if(code!=0)throw new Win32Exception((int)code,$"Windows не включила блокировку (0x{code:X}).");}

    public void Engage()
    {
        if(Active)return;
        var memory=new List<IntPtr>();
        IntPtr Keep<T>(T value) where T:struct
        {
            var place=Marshal.AllocHGlobal(Marshal.SizeOf<T>());memory.Add(place);
            Marshal.StructureToPtr(value,place,false);return place;
        }
        var name=Marshal.StringToHGlobalUni("Moonlithe");memory.Add(name);
        var display=new Display{Name=name};
        IntPtr opened=IntPtr.Zero;
        try
        {
            var session=new SessionInfo{Display=display,Flags=1,Wait=3000};
            Must(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,ref session,out opened));
            Must(FwpmTransactionBegin0(opened,0));
            var layer=new Sublayer{Key=Guid.NewGuid(),Display=display,Weight=ushort.MaxValue};
            Must(FwpmSubLayerAdd0(opened,ref layer,IntPtr.Zero));
            void Add(Guid where,byte weight,uint verdict,Condition? condition)
            {
                var filter=new Filter{Display=display,Layer=where,Sublayer=layer.Key,Weight=new(){Type=Uint8,Data=weight},Action=new(){Type=verdict}};
                if(condition is Condition c){filter.Count=1;filter.Conditions=Keep(c);}
                Must(FwpmFilterAdd0(opened,ref filter,IntPtr.Zero,out _));
            }
            foreach(var where in new[]{Connect4,Connect6})
            {
                Add(where,15,Permit,new Condition{Field=Flags,Match=AllSet,Value=new(){Type=Uint32,Data=1}}); // loopback
                Add(where,14,Block,new Condition{Field=RemotePort,Match=Equal,Value=new(){Type=Uint16,Data=53}});
                Add(where,0,Block,null);
            }
            foreach(string range in Local)
            {
                var net=IPNetwork.Parse(range);var bytes=net.BaseAddress.GetAddressBytes();
                bool six=bytes.Length==16;
                IntPtr place;
                if(six)
                {
                    place=Marshal.AllocHGlobal(17);memory.Add(place);
                    Marshal.Copy(bytes,0,place,16);Marshal.WriteByte(place,16,(byte)net.PrefixLength);
                }
                else
                {
                    place=Marshal.AllocHGlobal(8);memory.Add(place);
                    Marshal.WriteInt32(place,(int)BinaryPrimitives.ReadUInt32BigEndian(bytes));
                    Marshal.WriteInt32(place,4,(int)(uint.MaxValue<<(32-net.PrefixLength)));
                }
                Add(six?Connect6:Connect4,10,Permit,new Condition{Field=RemoteAddress,Match=Equal,Value=new(){Type=six?Mask6:Mask4,Data=(ulong)place}});
            }
            Must(FwpmTransactionCommit0(opened));
            engine=opened;opened=IntPtr.Zero;
        }
        finally
        {
            // Closing the session also drops a transaction that did not finish.
            if(opened!=IntPtr.Zero)FwpmEngineClose0(opened);
            foreach(var place in memory)Marshal.FreeHGlobal(place);
        }
    }
    public void Release()
    {
        if(!Active)return;
        FwpmEngineClose0(engine);engine=IntPtr.Zero;
    }
    public void Dispose()=>Release();
}
