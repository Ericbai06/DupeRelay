namespace ONI_Together.HeadlessTests;

internal static partial class MacNativeSha256RegressionTests
{
    private const string Fixture = """
        using System;
        using System.IO;
        using System.Linq;
        using System.Reflection;
        using System.Runtime.InteropServices;
        using System.Security.Cryptography;
        using System.Threading.Tasks;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        public static unsafe class Grid {
            public static int WidthInCells,HeightInCells;
            public static ushort* elementIdx;
            public static float* mass,temperature;
            public static byte* diseaseIdx;
            public static int* diseaseCount;
        }
        namespace ONI_Together.Multiplayer.Common.Protocol {
            public sealed class ImmutablePayload {
                public readonly byte[] Bytes;public ImmutablePayload(byte[] bytes){Bytes=(byte[])bytes.Clone();}
            }
        }
        namespace ONI_Together.Multiplayer.Common.Syncing {
            public interface IPhysicalGridSnapshotContributor : ONI_Together.Multiplayer.GameBridge.Simulation.IReadOnlyStateHashContributor {
                PhysicalGridSnapshot CapturePhysicalGrid();
            }
            public sealed class PhysicalGridSnapshot {
                public const int BytesPerCell=15;
                public readonly byte[] Cells;
                public PhysicalGridSnapshot(int width,int height,byte[] bytes){Cells=(byte[])bytes.Clone();}
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Simulation {
            public interface IReadOnlyStateHashContributor {
                string ContributorId{get;}
                ONI_Together.Multiplayer.Common.Protocol.ImmutablePayload CaptureCanonicalState();
            }
        }
        public static unsafe class ShaParityProbe {
            private static void Check(bool condition,string detail){if(!condition)throw new Exception(detail);}
            private static byte[] LegacyDigest(IntPtr[] fields,int width,int height) {
                // Independent copy of the previous 65536-byte transfer path.
                // The production implementation is never used as its oracle.
                using(var hash=SHA256.Create()) {
                    byte[] buffer=new byte[65536],header=new byte[12];
                    Buffer.BlockCopy(BitConverter.GetBytes(1),0,header,0,4);
                    Buffer.BlockCopy(BitConverter.GetBytes(width),0,header,4,4);
                    Buffer.BlockCopy(BitConverter.GetBytes(height),0,header,8,4);
                    hash.TransformBlock(header,0,header.Length,header,0);
                    int cells=checked(width*height);int[] lengths={cells*2,cells*4,cells*4,cells,cells*4};
                    for(int field=0;field<fields.Length;field++) {
                        for(int offset=0;offset<lengths[field];) {
                            int count=Math.Min(buffer.Length,lengths[field]-offset);
                            Marshal.Copy(IntPtr.Add(fields[field],offset),buffer,0,count);
                            hash.TransformBlock(buffer,0,count,buffer,0);offset+=count;
                        }
                    }
                    hash.TransformFinalBlock(Array.Empty<byte>(),0,0);return hash.Hash;
                }
            }
            public static void Run() {
                foreach(int cells in new[]{1,17,16383,16384,16385,65535,65536,65537,196608})VerifyGrid(cells,1);
                VerifyGrid(257,193);
        #if OS_MAC
                VerifyNativeBoundaries();
        #endif
            }
            private static void VerifyGrid(int width,int height) {
                int cells=width*height;int[] strides={2,4,4,1,4};
                IntPtr[] fields=strides.Select(stride=>Marshal.AllocHGlobal(cells*stride)).ToArray();
                try {
                    Grid.WidthInCells=width;Grid.HeightInCells=height;
                    Grid.elementIdx=(ushort*)fields[0];Grid.mass=(float*)fields[1];Grid.temperature=(float*)fields[2];
                    Grid.diseaseIdx=(byte*)fields[3];Grid.diseaseCount=(int*)fields[4];
                    for(int field=0;field<fields.Length;field++)
                        for(int offset=0;offset<cells*strides[field];offset++)
                            Marshal.WriteByte(fields[field],offset,unchecked((byte)(offset*131+field*19)));
                    // Raw IEEE754 patterns, including distinct NaN payloads,
                    // signaling NaN, infinities and both signs of zero.
                    int[] floats={0,unchecked((int)0x80000000),0x7fc00001,0x7fc00002,0x7f800001,
                        0x7f800000,unchecked((int)0xff800000),unchecked((int)0xffc00009)};
                    for(int cell=0;cell<Math.Min(cells,floats.Length);cell++) {
                        Marshal.WriteInt32(fields[1],cell*4,floats[cell]);
                        Marshal.WriteInt32(fields[2],cell*4,floats[floats.Length-1-cell]);
                    }
                    var contributor=new NativePhysicalGridStateContributor();
                    // The snapshot shares the same real pointer inputs. Preserve
                    // each field's raw bits while packing the interleaved cells.
                    byte[] packed=contributor.CapturePhysicalGrid().Cells;
                    Check(packed.Length==cells*15,"snapshot length differs from dense grid");
                    int[] offsets={0,2,6,10,11};
                    for(int cell=0;cell<cells;cell++) {
                        for(int field=0;field<fields.Length;field++)
                            for(int part=0;part<strides[field];part++)
                                Check(packed[cell*15+offsets[field]+part]==Marshal.ReadByte(fields[field],cell*strides[field]+part),"snapshot changed field bits");
                    }
                    Check(contributor.ContributorId=="native.physical-grid/v1","physical contributor identity changed");
                    byte[] expected=LegacyDigest(fields,width,height);
                    Check(expected.SequenceEqual(contributor.CaptureCanonicalState().Bytes),"old/new digest differs at "+width+"x"+height);
                    for(int field=0;field<fields.Length;field++) {
                        int length=cells*strides[field];
                        foreach(int offset in new[]{0,length/2,length-1,65535,65536}.Where(offset=>offset<length).Distinct()) {
                            byte previous=Marshal.ReadByte(fields[field],offset);
                            Marshal.WriteByte(fields[field],offset,(byte)(previous^0x80));
                            byte[] changed=contributor.CaptureCanonicalState().Bytes;
                            Check(!expected.SequenceEqual(changed),"field/cell mutation was lost: "+field+"/"+offset);
                            Check(LegacyDigest(fields,width,height).SequenceEqual(changed),"mutation changed digest encoding");
                            Marshal.WriteByte(fields[field],offset,previous);
                        }
                    }
                    Parallel.For(0,12,index=> {
                        var current=index%2==0?contributor:new NativePhysicalGridStateContributor();
                        Check(expected.SequenceEqual(current.CaptureCanonicalState().Bytes),"concurrent digest mixed native contexts");
                    });
                    if(width!=height) {
                        Grid.WidthInCells=height;Grid.HeightInCells=width;
                        byte[] swapped=contributor.CaptureCanonicalState().Bytes;
                        Check(!expected.SequenceEqual(swapped) && LegacyDigest(fields,height,width).SequenceEqual(swapped),
                            "dimension header changed or was omitted");
                    }
                } finally {
                    Grid.elementIdx=null;Grid.mass=null;Grid.temperature=null;Grid.diseaseIdx=null;Grid.diseaseCount=null;
                    foreach(IntPtr field in fields)Marshal.FreeHGlobal(field);
                }
            }
        #if OS_MAC
            private static void VerifyNativeBoundaries() {
                foreach(int length in new[]{0,1,55,56,63,64,65,65535,65536,65537,131072}) {
                    byte[] data=new byte[length];for(int i=0;i<data.Length;i++)data[i]=unchecked((byte)(i*73+19));
                    byte[] expected=SHA256.HashData(data);
                    fixed(byte* input=data) {
                        foreach(int chunk in new[]{1,63,64,65536,65537}) {
                            using(var hash=new MacNativeSha256()) {
                                hash.Append(IntPtr.Zero,0);
                                for(int offset=0;offset<length;offset+=Math.Min(chunk,length-offset))
                                    hash.Append((IntPtr)(input+offset),Math.Min(chunk,length-offset));
                                Check(expected.SequenceEqual(hash.Finish()),"native streaming boundary mismatch at "+length+"/"+chunk);
                                bool closed=false;try{hash.Append(IntPtr.Zero,0);}catch(InvalidOperationException){closed=true;}
                                Check(closed,"finalized context was reused");
                            }
                        }
                    }
                }
                using(var hash=new MacNativeSha256()) {
                    bool badLength=false;try{hash.Append(IntPtr.Zero,-1);}catch(ArgumentOutOfRangeException){badLength=true;}
                    Check(badLength,"negative input length was accepted");
                    bool badPointer=false;try{hash.Append(IntPtr.Zero,1);}catch(InvalidOperationException){badPointer=true;}
                    Check(badPointer,"nonempty null native input was accepted");
                }
                foreach(string operation in new[]{"initialization","update","finalization"}) {
                    bool surfaced=false;
                    try{typeof(MacNativeSha256).GetMethod("RequireSuccess",BindingFlags.Static|BindingFlags.NonPublic)
                        .Invoke(null,new object[]{0,operation});}
                    catch(TargetInvocationException error){surfaced=error.InnerException is CryptographicException;}
                    Check(surfaced,"native "+operation+" failure was hidden");
                }
            }
        #endif
        }
        """;
}
