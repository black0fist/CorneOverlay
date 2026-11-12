using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.IO;

namespace CorneOverlay;

// Only the vendor-defined QMK raw interface is opened; normal keyboard input is untouched.
sealed class Hid : IDisposable
{
    readonly SafeFileHandle handle;
    readonly FileStream stream;
    public string Path { get; }
    public ushort Vid, Pid;
    public int InputLength, OutputLength;
    Hid(string path, SafeFileHandle h, ushort vid, ushort pid, int input, int output)
    { Path=path; handle=h; Vid=vid; Pid=pid; InputLength=input; OutputLength=output; stream=new FileStream(h,FileAccess.ReadWrite,64,true); }

    // A timed-out or failed query may leave a late reply in the pipe, so the handle is marked broken and the caller reconnects.
    bool broken;
    public async Task<byte[]> Query(byte[] command, CancellationToken stop)
    {
        if(broken) throw new IOException("HID device needs reconnect");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(600);
        try {
            var report=new byte[OutputLength];
            Array.Copy(command,0,report,1,Math.Min(command.Length,report.Length-1));
            await stream.WriteAsync(report,timeout.Token);
            var answer=new byte[InputLength];
            int n=await stream.ReadAsync(answer,timeout.Token);
            if(n<33) throw new IOException("Short HID report");
            return answer.Skip(1).Take(32).ToArray();
        }
        catch(OperationCanceledException) {
            if(stop.IsCancellationRequested) throw;
            broken=true; throw new IOException("HID query timed out");
        }
        catch {
            broken=true; throw;
        }
    }
    public void Dispose() { stream.Dispose(); handle.Dispose(); }

    public static IEnumerable<Hid> Enumerate()
    {
        HidD_GetHidGuid(out var guid);
        var set=SetupDiGetClassDevs(ref guid,null,IntPtr.Zero,0x12);
        if(set==new IntPtr(-1)) yield break;
        try {
            for(uint i=0;;i++) {
                var data=new InterfaceData { Size=Marshal.SizeOf<InterfaceData>() };
                if(!SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref guid,i,ref data)) break;
                SetupDiGetDeviceInterfaceDetail(set,ref data,IntPtr.Zero,0,out uint size,IntPtr.Zero);
                var detail=Marshal.AllocHGlobal((int)size);
                try {
                    Marshal.WriteInt32(detail,IntPtr.Size==8?8:6);
                    if(!SetupDiGetDeviceInterfaceDetail(set,ref data,detail,size,out _,IntPtr.Zero)) continue;
                    string path=Marshal.PtrToStringUni(detail+4)!;
                    var h=CreateFile(path,0xC0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
                    if(h.IsInvalid) { h.Dispose(); continue; }
                    var attr=new Attributes { Size=Marshal.SizeOf<Attributes>() };
                    bool ok=HidD_GetAttributes(h,ref attr);
                    bool raw=false; Caps caps=default;
                    if(HidD_GetPreparsedData(h,out var pp)) {
                        try { raw=HidP_GetCaps(pp,out caps)>=0 && caps.UsagePage==0xFF60 && caps.Usage==0x61; }
                        finally { HidD_FreePreparsedData(pp); }
                    }
                    if(ok && raw && caps.InputLength>=33 && caps.OutputLength>=33)
                        yield return new Hid(path,h,attr.Vid,attr.Pid,caps.InputLength,caps.OutputLength);
                    else h.Dispose();
                } finally { Marshal.FreeHGlobal(detail); }
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
    }
    [StructLayout(LayoutKind.Sequential)] struct InterfaceData { public int Size; public Guid ClassGuid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Attributes { public int Size; public ushort Vid,Pid,Version; }
    [StructLayout(LayoutKind.Sequential)] struct Caps {
        public ushort Usage,UsagePage,InputLength,OutputLength,FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=17)] public ushort[] Reserved;
        public ushort LinkNodes,InputButtons,InputValues,InputIndices,OutputButtons,OutputValues,OutputIndices,FeatureButtons,FeatureValues,FeatureIndices;
    }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h,ref Attributes a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data,out Caps caps);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid guid,string? enumerator,IntPtr parent,uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set,IntPtr dev,ref Guid guid,uint index,ref InterfaceData data);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set,ref InterfaceData data,IntPtr detail,uint size,out uint needed,IntPtr dev);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
}
