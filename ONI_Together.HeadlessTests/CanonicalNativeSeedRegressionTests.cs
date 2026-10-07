using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalNativeSeedRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        string Code(string path) => SourceCommentBlanking.Uncommented(Read(path));
        string catalog = Code("Harmony/NativeHarmonyTargetCatalog.Abi.cs");
        Require(catalog.Contains("\"sim.start\"", StringComparison.Ordinal)
            && catalog.Contains("Signature(typeof(Sim), nameof(Sim.Start), typeof(void), true)",
                StringComparison.Ordinal), "seed target must be the static managed Sim.Start boundary");
        string bootstrap = Code("Harmony/NativeHarmonyBootstrap.cs");
        Require(bootstrap.Contains("catalog.Get(\"sim.start\")", StringComparison.Ordinal)
            && bootstrap.Contains("nameof(CanonicalNativeSeedPrefix)", StringComparison.Ordinal),
            "native seed prefix is not installed");
        NativeWorldTransientStateRegressionTests.VerifyInstalledStartBoundary();
        string seed = Code("Simulation/CanonicalNativeSeed.cs");
        Require(seed.Contains("if (!CanonicalSessionWindow.IsOpen) return;", StringComparison.Ordinal)
            && !seed.Contains("lease", StringComparison.Ordinal)
            && !seed.Contains("Tick", StringComparison.Ordinal),
            "initial seed must use only the session gate, never the peer's loading tick");

        bool mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
        var options = new CSharpParseOptions(preprocessorSymbols: mac ? ["OS_MAC"] : []);
        string probe = """
            using System;
            using System.Runtime.InteropServices;
            public static class Grid { public static int WidthInCells = 8, HeightInCells = 10; }
            namespace ONI_Together.Diagnostics {
                public static class ProductionLog { public static void Log(string message) {} }
            }
            namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
                public static class CanonicalSessionWindow { public static bool IsOpen; }
                public static class SeedProbe {
                    private static void Require(bool value) {
                        if (!value) throw new Exception("native seed fixture assertion failed");
                    }
                    private static void Refuses(Action action) {
                        try { action(); }
                        catch (InvalidOperationException) { return; }
                        throw new Exception("invalid seed operation was accepted");
                    }
                    public static void Run() {
                        // The real production gate must leave single-player alone,
                        // even when this process has no SimDLL image loaded.
                        CanonicalSessionWindow.IsOpen = false;
                        CanonicalNativeSeed.BeforeStart();
                        IntPtr data = Marshal.AllocHGlobal(40);
                        IntPtr slot = Marshal.AllocHGlobal(8);
                        try {
                            byte[] original = new byte[40];
                            for (int i = 0; i < original.Length; i++) original[i] = 0xA7;
                            Buffer.BlockCopy(BitConverter.GetBytes(10), 0, original, 0, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(12), 0, original, 4, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(80), 0, original, 8, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(1234567u), 0, original, 12, 4);
                            Marshal.Copy(original, 0, data, original.Length);
                            Marshal.WriteIntPtr(slot, data);
                            int writes = 0;
                            Func<IntPtr, int, byte[]> read = (address, length) => {
            #if OS_MAC
                                return CanonicalNativeSeedMac.ReadMemory(address, length);
            #else
                                bool valid = (address == slot && length == 8)
                                    || (address == data && length == 16);
                                if (!valid) throw new InvalidOperationException("fixture bounds");
                                byte[] result = new byte[length];
                                Marshal.Copy(address, result, 0, length);
                                return result;
            #endif
                            };
                            Action<IntPtr, byte[]> write = (address, bytes) => {
                                Require(address == IntPtr.Add(data, 12) && bytes.Length == 4);
                                writes++;
            #if OS_MAC
                                CanonicalNativeSeedMac.WriteMemory(address, bytes);
            #else
                                Marshal.Copy(bytes, 0, address, bytes.Length);
            #endif
                            };
                            uint previous = CanonicalNativeSeed.ApplyToMemory(slot, 8, 10, read, write);
                            Require(previous == 1234567u && writes == 1);
                            byte[] after = new byte[40];
                            Marshal.Copy(data, after, 0, after.Length);
                            for (int i = 0; i < after.Length; i++)
                                if (i < 12 || i >= 16) Require(after[i] == original[i]);
                            Require(BitConverter.ToUInt32(after, 12) == CanonicalNativeSeed.Seed);
                            Require(CanonicalNativeSeed.ApplyToMemory(slot, 8, 10, read, write)
                                == CanonicalNativeSeed.Seed);
                            writes = 0;
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(slot, 9, 10, read, write));
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(slot, 8, 0, read, write));
                            Marshal.WriteInt32(data, 8, 79);
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(slot, 8, 10, read, write));
                            Marshal.WriteInt32(data, 8, 80);
                            Marshal.WriteIntPtr(slot, IntPtr.Zero);
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(slot, 8, 10, read, write));
                            Marshal.WriteIntPtr(slot, data);
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(IntPtr.Zero, 8, 10, read, write));
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(slot, 8, 10,
                                (address, length) => new byte[length - 1], write));
                            Require(writes == 0);
                            Marshal.Copy(original, 0, data, original.Length);
                            Refuses(() => CanonicalNativeSeed.ApplyToMemory(slot, 8, 10, read,
                                (address, bytes) => {})); // A failed write cannot look successful.
            #if OS_MAC
                            byte[] image = new byte[56];
                            Buffer.BlockCopy(BitConverter.GetBytes(0xfeedfacfu), 0, image, 0, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(0x01000007), 0, image, 4, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(1), 0, image, 16, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(24), 0, image, 20, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(0x1b), 0, image, 32, 4);
                            Buffer.BlockCopy(BitConverter.GetBytes(24), 0, image, 36, 4);
                            for (int i = 0; i < 16; i++) image[40 + i] = Convert.ToByte(
                                "d3dee56eadca35a1bd11fd729d8bd7af".Substring(i * 2, 2), 16);
                            CanonicalNativeSeedMac.ValidateImageUuid(image);
                            image[36] = 16;
                            Refuses(() => CanonicalNativeSeedMac.ValidateImageUuid(image));
                            image[36] = 24;
                            image[32] = 0x1c;
                            Refuses(() => CanonicalNativeSeedMac.ValidateImageUuid(image));
                            image[32] = 0x1b;
                            image[40] ^= 1;
                            Refuses(() => CanonicalNativeSeedMac.ValidateImageUuid(image));
                            Refuses(() => CanonicalNativeSeedMac.ReadMemory(new IntPtr(4096), 8));
                            Refuses(() => CanonicalNativeSeedMac.WriteMemory(new IntPtr(4096), new byte[4]));
                            Refuses(() => CanonicalNativeSeedMac.WriteMemory(data, new byte[8]));
            #else
                            CanonicalSessionWindow.IsOpen = true;
                            Refuses(CanonicalNativeSeed.BeforeStart);
            #endif
                        }
                        finally { Marshal.FreeHGlobal(slot); Marshal.FreeHGlobal(data); }
                    }
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("NativeSeedFixture_" + Guid.NewGuid(),
            new[] {
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalNativeSeed.cs"), options),
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalNativeSeedMac.cs"), options),
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalNativeElementChunkInfoMac.cs"), options),
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalNativeElementChunkInfoPatch.cs"), options),
                CSharpSyntaxTree.ParseText(Read("Simulation/CanonicalNativeFrameBoundaryMac.cs"), options),
                CSharpSyntaxTree.ParseText(probe, options)
            }, trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "native seed fixture compilation failed: " + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Simulation.SeedProbe")!
            .GetMethod("Run")!.Invoke(null, null);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
