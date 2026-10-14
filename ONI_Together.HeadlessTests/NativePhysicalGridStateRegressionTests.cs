using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class NativePhysicalGridStateRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native/Simulation");
        var port = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "NativeCanonicalSimulationStatePort.cs"))).GetRoot();
        string Split(string name) => port.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(property => property.Identifier.ValueText == name).ToString();
        Require(Split("SplitContributors").Contains("_physicalGrid", StringComparison.Ordinal)
            && !Split("ObservationContributors").Contains("_physicalGrid", StringComparison.Ordinal),
            "physical grid must enter the enforced digest, not observation-only data");
        string fixture = """
            using System;
            using System.IO;
            using System.Linq;
            using System.Runtime.InteropServices;
            using System.Security.Cryptography;
            public static unsafe class Grid {
                public static int WidthInCells=200,HeightInCells=100;
                public static ushort* elementIdx;
                public static float* mass,temperature;
                public static byte* diseaseIdx;
                public static int* diseaseCount;
            }
            namespace ONI_Together.Multiplayer.Common.Protocol {
                public sealed class ImmutablePayload {public byte[] Bytes;public ImmutablePayload(byte[] b){Bytes=(byte[])b.Clone();}}
            }
            namespace ONI_Together.Multiplayer.Common.Syncing {
                public interface IPhysicalGridSnapshotContributor : ONI_Together.Multiplayer.GameBridge.Simulation.IReadOnlyStateHashContributor { PhysicalGridSnapshot CapturePhysicalGrid(); }
                public sealed class PhysicalGridSnapshot { public const int BytesPerCell=15; public byte[] Cells; public PhysicalGridSnapshot(int w,int h,byte[] b){Cells=(byte[])b.Clone();} }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Simulation {
                public interface IReadOnlyStateHashContributor {
                    string ContributorId{get;}
                    ONI_Together.Multiplayer.Common.Protocol.ImmutablePayload CaptureCanonicalState();
                }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static unsafe class Probe {
                    static void Check(bool value){if(!value)throw new Exception("physical grid regression failed");}
                    static void Refuses(Action action) {
                        try{action();}catch(InvalidOperationException){return;}
                        throw new Exception("unavailable physical grid was accepted");
                    }
                    public static void Run() {
                        const int n=20000; // float arrays cross the contributor's transfer-buffer boundary
                        IntPtr[] fields={Marshal.AllocHGlobal(n*2),Marshal.AllocHGlobal(n*4),Marshal.AllocHGlobal(n*4),Marshal.AllocHGlobal(n),Marshal.AllocHGlobal(n*4)};
                        try {
                            Grid.elementIdx=(ushort*)fields[0];Grid.mass=(float*)fields[1];Grid.temperature=(float*)fields[2];
                            Grid.diseaseIdx=(byte*)fields[3];Grid.diseaseCount=(int*)fields[4];
                            for(int i=0;i<n;i++){Grid.elementIdx[i]=42;Grid.mass[i]=100f;Grid.temperature[i]=300f;Grid.diseaseIdx[i]=255;Grid.diseaseCount[i]=0;}
                            var contributor=new NativePhysicalGridStateContributor();
                            byte[] original=contributor.CaptureCanonicalState().Bytes;
                            byte[] packed=contributor.CapturePhysicalGrid().Cells;
                            Check(packed.Length==n*15 && BitConverter.ToUInt16(packed,0)==42 && BitConverter.ToSingle(packed,2)==100f && BitConverter.ToSingle(packed,6)==300f && packed[10]==255 && BitConverter.ToInt32(packed,11)==0);
                            using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
                            writer.Write(1);writer.Write(200);writer.Write(100);
                            for(int i=0;i<n;i++)writer.Write((ushort)42);
                            for(int i=0;i<n;i++)writer.Write(100f);
                            for(int i=0;i<n;i++)writer.Write(300f);
                            for(int i=0;i<n;i++)writer.Write((byte)255);
                            for(int i=0;i<n;i++)writer.Write(0);
                            writer.Flush();Check(original.SequenceEqual(SHA256.HashData(stream.ToArray())));
                            for(int field=0;field<fields.Length;field++) {
                                int stride=field==0?2:field==3?1:4;
                                int offset=(n-1)*stride;byte previous=Marshal.ReadByte(fields[field],offset);
                                Marshal.WriteByte(fields[field],offset,(byte)(previous^1));
                                Check(!original.SequenceEqual(contributor.CaptureCanonicalState().Bytes));
                                Marshal.WriteByte(fields[field],offset,previous);
                                Check(original.SequenceEqual(contributor.CaptureCanonicalState().Bytes));
                            }
                            // Same total mass and sample count must not hide different cells.
                            Grid.mass[0]+=1f;Grid.mass[n-1]-=1f;
                            Check(!original.SequenceEqual(contributor.CaptureCanonicalState().Bytes));
                            Grid.mass[0]=Grid.mass[n-1]=100f;
                            Grid.WidthInCells=100;Grid.HeightInCells=200;
                            Check(!original.SequenceEqual(contributor.CaptureCanonicalState().Bytes));
                            Grid.WidthInCells=200;Grid.HeightInCells=100;
                            // Preserve signed zero and NaN payloads rather than normalizing floats.
                            Marshal.WriteInt32(fields[2],0,0);byte[] zero=contributor.CaptureCanonicalState().Bytes;
                            Marshal.WriteInt32(fields[2],0,unchecked((int)0x80000000));Check(!zero.SequenceEqual(contributor.CaptureCanonicalState().Bytes));
                            Marshal.WriteInt32(fields[2],0,0x7fc00001);byte[] nan=contributor.CaptureCanonicalState().Bytes;
                            Marshal.WriteInt32(fields[2],0,0x7fc00002);Check(!nan.SequenceEqual(contributor.CaptureCanonicalState().Bytes));
                            Grid.mass=null;Refuses(()=>contributor.CaptureCanonicalState());Grid.mass=(float*)fields[1];
                            Grid.WidthInCells=0;Refuses(()=>contributor.CaptureCanonicalState());
                        } finally {foreach(var field in fields)Marshal.FreeHGlobal(field);}
                    }
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("PhysicalGrid_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "NativePhysicalGridStateContributor.cs"))), CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var bytes = new MemoryStream(); var result = compilation.Emit(bytes);
        Require(result.Success, string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.Probe")!
            .GetMethod("Run")!.Invoke(null, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
