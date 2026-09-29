using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class AgentDesyncCaptureRegressionTests
{
    internal static void Verify()
    {
        string source = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/DebugTools/AgentControl/AgentDesyncCaptureBuffer.cs");
        string fixture = """
            using System;
            using System.Linq;
            using System.Runtime.InteropServices;
            using System.IO;
            using System.IO.Compression;
            using System.Collections.Generic;
            namespace ONI_Together.DebugTools.AgentControl {
                public static class CaptureProbe {
                    static void Check(bool ok) { if (!ok) throw new Exception("capture regression failed"); }
                    static AgentDesyncCaptureFrame Frame(int n, long tick) => new AgentDesyncCaptureFrame {
                        Grid=new byte[n],Tick=tick,Diagnostics="{}",Phase="PostExecution",
                        Generation=1,Sequence=0,CaptureIndex=tick,Width=1,Height=1,CaptureMilliseconds=0 };
                    public static void Run() {
                        var ring=new AgentDesyncCaptureBuffer(2,4096);
                        ring.Add(Frame(15,1));ring.Add(Frame(15,2));ring.Add(Frame(15,3));
                        Check(ring.Frames.Count==2 && ring.Frames.Peek().Tick==2 && ring.DroppedFrames==1);
                        Check(ring.Bytes==1058 && ring.DroppedBytes==529);
                        var spillRing=new AgentDesyncCaptureBuffer(1,4096);long persisted=0;
                        spillRing.Spill=frame=>{persisted=frame.Tick;return true;};
                        spillRing.Add(Frame(15,1));spillRing.Add(Frame(15,2));
                        Check(persisted==1 && spillRing.DroppedFrames==0 && spillRing.Frames.Peek().Tick==2);
                        spillRing.Spill=frame=>false;spillRing.Add(Frame(15,3));
                        Check(spillRing.DroppedFrames==1 && spillRing.Frames.Peek().Tick==3);
                        var bytesRing=new AgentDesyncCaptureBuffer(99,1058);
                        bytesRing.Add(Frame(15,1));bytesRing.Add(Frame(15,2));bytesRing.Add(Frame(15,3));
                        Check(bytesRing.Frames.Count==2 && bytesRing.DroppedFrames==1);
                        bool refused=false;try{bytesRing.Add(Frame(2000,4));}catch(InvalidOperationException){refused=true;}
                        Check(refused && bytesRing.Frames.Count==2 && bytesRing.DroppedFrames==2);
                        var pointers=new IntPtr[5];int[] strides={2,4,4,1,4};
                        try {
                            for(int f=0;f<5;f++) {
                                pointers[f]=Marshal.AllocHGlobal(2*strides[f]);
                                for(int i=0;i<2*strides[f];i++)Marshal.WriteByte(pointers[f],i,(byte)(f*32+i));
                            }
                            // Include distinct NaN payload and signed zero bytes without float conversion.
                            Marshal.WriteInt32(pointers[1],0,unchecked((int)0x80000000));
                            Marshal.WriteInt32(pointers[1],4,unchecked((int)0x7fc00002));
                            var grid=AgentDesyncCaptureBuffer.CopyGrid(2,1,pointers[0],pointers[1],pointers[2],pointers[3],pointers[4]);
                            Check(grid.Length==30);int offset=0;
                            for(int f=0;f<5;f++)for(int i=0;i<2*strides[f];i++)Check(grid[offset++]==Marshal.ReadByte(pointers[f],i));
                            Marshal.WriteByte(pointers[4],7,255);
                            var changed=AgentDesyncCaptureBuffer.CopyGrid(2,1,pointers[0],pointers[1],pointers[2],pointers[3],pointers[4]);
                            Check(grid[29]!=changed[29]); // dense final cell cannot escape capture
                            refused=false;
                            try{AgentDesyncCaptureBuffer.CopyGrid(2,1,IntPtr.Zero,pointers[1],pointers[2],pointers[3],pointers[4]);}
                            catch(InvalidOperationException){refused=true;}Check(refused);
                            refused=false;
                            try{AgentDesyncCaptureBuffer.CopyGrid(int.MaxValue,2,pointers[0],pointers[1],pointers[2],pointers[3],pointers[4]);}
                            catch(OverflowException){refused=true;}Check(refused);
                        }finally{foreach(var p in pointers)if(p!=IntPtr.Zero)Marshal.FreeHGlobal(p);}
                        TestStorage();
                    }
                    static void TestStorage() {
                        string directory=Path.Combine(Path.GetTempPath(), "oni-capture-storage-"+Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(directory);
                        try {
                            var expected=new Dictionary<long,byte[]>();
                            var store=new AgentDesyncCaptureStorage(directory,12000,1000000,100,4);
                            var random=new Random(72);byte[] baseline=new byte[4099];random.NextBytes(baseline);
                            for(int tick=1;tick<=80;tick++) {
                                var frame=Frame(baseline.Length,tick);frame.Grid=(byte[])baseline.Clone();
                                frame.Grid[tick%baseline.Length]^=(byte)tick;
                                expected[tick]=(byte[])frame.Grid.Clone();store.Add(frame,"{}");
                                if(tick==2)Check(store.Frames[1].DiskBytes<store.Frames[0].DiskBytes/8);
                            }
                            Check(store.EvictedFrames>0 && store.Frames.Last().CaptureIndex==80 && store.DiskBytes<=12000);
                            Check(store.Frames[0].BaseGridFile==null);
                            var decoded=new Dictionary<string,byte[]>();
                            foreach(var stored in store.Frames) {
                                using var input=File.OpenRead(Path.Combine(directory,stored.GridFile));
                                using var gzip=new GZipStream(input,CompressionMode.Decompress);using var output=new MemoryStream();gzip.CopyTo(output);
                                byte[] raw=output.ToArray();
                                if(stored.BaseGridFile!=null) {Check(decoded.ContainsKey(stored.BaseGridFile));raw=AgentDesyncCaptureStorage.Xor(raw,decoded[stored.BaseGridFile]);}
                                Check(raw.SequenceEqual(expected[stored.CaptureIndex]));decoded[stored.GridFile]=raw;
                            }
                            Check(Directory.GetFiles(directory,"*.gz").Length==store.Frames.Count);
                            // Metadata exhaustion and frame-count exhaustion must also retain the latest window.
                            var metadataStore=new AgentDesyncCaptureStorage(directory,1000000,600,100,32);
                            for(int tick=101;tick<=115;tick++)metadataStore.Add(Frame(99,tick),"{}");
                            Check(metadataStore.Frames.Last().CaptureIndex==115 && metadataStore.EvictedFrames>0);
                            Check(metadataStore.Frames[0].BaseGridFile==null && metadataStore.MetadataBytes<=600);
                            var frameStore=new AgentDesyncCaptureStorage(directory,1000000,1000000,3,32);
                            for(int tick=201;tick<=213;tick++)frameStore.Add(Frame(99,tick),"{}");
                            Check(frameStore.Frames.Last().CaptureIndex==213 && frameStore.EvictedFrames>0 && frameStore.Frames.Count<=3);
                            var generation=Frame(99,214);generation.Generation=2;frameStore.Add(generation,"{}");
                            Check(frameStore.Frames.Last().BaseGridFile==null);
                            var dimension=Frame(99,215);dimension.Generation=2;dimension.Width=3;frameStore.Add(dimension,"{}");
                            Check(frameStore.Frames.Last().BaseGridFile==null);
                            var intervalStore=new AgentDesyncCaptureStorage(directory,1000000,1000000,100);
                            for(int tick=301;tick<=333;tick++)intervalStore.Add(Frame(99,tick),"{}");
                            Check(intervalStore.Frames[0].BaseGridFile==null && intervalStore.Frames[31].BaseGridFile!=null && intervalStore.Frames[32].BaseGridFile==null);
                            byte[] xor=AgentDesyncCaptureStorage.Xor(baseline,baseline);Check(xor.All(value=>value==0));
                        }finally{Directory.Delete(directory,true);}
                    }
                }
            }
            """;
        var options = new CSharpParseOptions(preprocessorSymbols: ["DEBUG"]);
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CaptureBuffer_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(source), options),
             CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!, "AgentDesyncCaptureStorage.cs")), options),
             CSharpSyntaxTree.ParseText(fixture, options)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.DebugTools.AgentControl.CaptureProbe")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
