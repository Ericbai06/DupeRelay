using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalNativeElementChunkInfoRegressionTests
{
    internal static void Verify()
    {
        string root = ModAssemblyFixture.RepositoryRoot();
        string source = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalNativeElementChunkInfoPatch.cs"));
        string macSource = File.ReadAllText(Path.Combine(root,
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation/CanonicalNativeElementChunkInfoMac.cs"));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var options = new CSharpParseOptions(preprocessorSymbols:
            RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? ["OS_MAC"] : []);
        var compilation = CSharpCompilation.Create("ThermalNativePatch_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source, options), CSharpSyntaxTree.ParseText(macSource, options),
                CSharpSyntaxTree.ParseText(Fixture + "\n" + NativeInstallFixture, options)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var emitted = new MemoryStream();
        var result = compilation.Emit(emitted);
        if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
        Assembly assembly = Assembly.Load(emitted.ToArray());
        byte[] wrapper = (byte[])assembly.GetType("ThermalPatchProbe")!.GetMethod("Run")!.Invoke(null, null)!;
        VerifyNativeImage(assembly);
        ExecuteNativeWrapper(wrapper);
    }

    private static string NativeImage()
        => Path.GetFullPath(Path.Combine(ModAssemblyFixture.ResolveGameLibs(),
            "../../../PlugIns/SimDLL.bundle/Contents/MacOS/SimDLL"));

    private static void VerifyNativeImage(Assembly fixture)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return;
        byte[] image = File.ReadAllBytes(NativeImage());
        string sha = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();
        if (sha != "d332d15417d4c6c32786682aa9b020dd43fde1839b19b5bcc985160a4fea5145")
            throw new InvalidOperationException("Native thermal regression refuses an unaudited SimDLL.");
        Type code = fixture.GetType("ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalNativeElementChunkInfoCode")!;
        foreach (var pair in new[] { ("OriginalCall", 0x148f7), ("GrowthContext", 0x148e2),
                     ("AppendEntry", 0x15780), ("Accumulation", 0x149de) })
        {
            byte[] expected = (byte[])code.GetField(pair.Item1, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            if (!image.AsSpan(pair.Item2, expected.Length).SequenceEqual(expected))
                throw new InvalidOperationException("744825 native signature differs: " + pair.Item1);
        }
    }

    private static void ExecuteNativeWrapper(byte[] wrapper)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return;
        string directory = Path.Combine(Path.GetTempPath(), "oni-thermal-wrapper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string code = Path.Combine(directory, "probe.c"), executable = Path.Combine(directory, "probe");
            string bytes = Path.Combine(directory, "wrapper.bin");
            File.WriteAllText(code, NativeFixture);
            File.WriteAllBytes(bytes, wrapper);
            Run("/usr/bin/clang", ["-arch", "x86_64", "-O0", "-Wall", "-Werror", code, "-o", executable]);
            // The headless runtime can be arm64; execute x64 bytes only in this
            // independent x64 process under Rosetta, never via an arm64 delegate.
            Run(executable, [bytes, NativeImage()]);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void Run(string executable, string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Native thermal regression process missing.");
        Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(true); throw new InvalidOperationException("Native thermal regression timed out."); }
        if (process.ExitCode != 0) throw new InvalidOperationException("Native thermal regression failed: "
            + output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
    }
}
