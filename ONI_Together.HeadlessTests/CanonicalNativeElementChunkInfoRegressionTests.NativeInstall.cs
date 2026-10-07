namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalNativeElementChunkInfoRegressionTests
{
    private const string NativeInstallFixture = """
        #if OS_MAC
        namespace ONI_Together.Diagnostics {
            public static class ProductionLog {public static int Count;public static void Log(string message){Count++;}}
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            internal static class CanonicalNativeSeedMac {
                internal static byte[] ReadMemory(System.IntPtr address,int count){
                    byte[] value=new byte[count];System.Runtime.InteropServices.Marshal.Copy(address,value,0,count);return value;}
            }
        }
        public static class NativeInstallProbe {
            const string Lib="/usr/lib/libSystem.B.dylib";
            [System.Runtime.InteropServices.DllImport(Lib,EntryPoint="dlsym")]
            static extern System.IntPtr Symbol(System.IntPtr library,string name);
            [System.Runtime.InteropServices.DllImport(Lib,EntryPoint="mach_vm_allocate")]
            static extern int Allocate(uint task,ref ulong address,ulong size,int flags);
            [System.Runtime.InteropServices.DllImport(Lib,EntryPoint="mach_vm_deallocate")]
            static extern int Free(uint task,ulong address,ulong size);
            [System.Runtime.InteropServices.DllImport(Lib,EntryPoint="mach_vm_protect")]
            static extern int Protect(uint task,ulong address,ulong size,int maximum,int protection);
            [System.Runtime.InteropServices.DllImport(Lib,EntryPoint="getpagesize")]
            static extern int PageSize();
            static void Check(bool value){if(!value)throw new System.Exception("Mach thermal install fixture failed");}
            static void Put(ulong image,int offset,byte[] value){
                System.Runtime.InteropServices.Marshal.Copy(value,0,new System.IntPtr((long)image+offset),value.Length);}
            public static void Run(){
                uint task=(uint)System.Runtime.InteropServices.Marshal.ReadInt32(Symbol(new System.IntPtr(-2),"mach_task_self_"));
                ulong image=0,stub=0;Check(Allocate(task,ref image,0x20000,1)==0);
                try {
                    Put(image,CanonicalNativeElementChunkInfoCode.ContextOffset,CanonicalNativeElementChunkInfoCode.GrowthContext);
                    Put(image,CanonicalNativeElementChunkInfoCode.CallOffset,CanonicalNativeElementChunkInfoCode.OriginalCall);
                    Put(image,CanonicalNativeElementChunkInfoCode.AppendOffset,CanonicalNativeElementChunkInfoCode.AppendEntry);
                    Put(image,0x149de,CanonicalNativeElementChunkInfoCode.Accumulation);
                    Check(Protect(task,image,0x20000,0,5)==0);
                    CanonicalNativeElementChunkInfoMac.Install(new System.IntPtr((long)image));
                    long site=(long)image+CanonicalNativeElementChunkInfoCode.CallOffset;
                    byte[] call=CanonicalNativeSeedMac.ReadMemory(new System.IntPtr(site),5);
                    stub=(ulong)(site+5+System.BitConverter.ToInt32(call,1));
                    byte[] code=CanonicalNativeElementChunkInfoCode.Wrapper((long)image+CanonicalNativeElementChunkInfoCode.AppendOffset);
                    CanonicalNativeElementChunkInfoCode.RequireBytes(CanonicalNativeSeedMac.ReadMemory(new System.IntPtr((long)stub),code.Length),code,"Mach RX wrapper");
                    CanonicalNativeElementChunkInfoMac.Install(new System.IntPtr((long)image));
                    Check(ONI_Together.Diagnostics.ProductionLog.Count==1);
                    Check(Protect(task,stub,(ulong)PageSize(),0,3)==0);
                    System.Runtime.InteropServices.Marshal.WriteByte(new System.IntPtr((long)stub),0x90);
                    Check(Protect(task,stub,(ulong)PageSize(),0,5)==0);
                    bool refused=false;try{CanonicalNativeElementChunkInfoMac.Install(new System.IntPtr((long)image));}
                    catch(System.InvalidOperationException){refused=true;}Check(refused);
                }finally {
                    // This fixture image never starts a worker or executes x64
                    // bytes in the arm64 test process. No live SimDLL is patched.
                    Check(Free(task,image,0x20000)==0);
                    if(stub!=0)Check(Free(task,stub,(ulong)PageSize())==0);
                }
            }
        }
        #endif
        """;
}
