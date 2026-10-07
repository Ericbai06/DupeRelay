using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static partial class MacNativeSha256RegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS physical grid native SHA-256 parity, boundaries and concurrency");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL physical grid native SHA-256: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native/Simulation");
        // Exercise the portable backend everywhere, and the real system dylib
        // on macOS. No fake crypto implementation stands in for CommonCrypto.
        foreach (bool native in OperatingSystem.IsMacOS() ? new[] { false, true } : new[] { false })
        {
            var options = new CSharpParseOptions(preprocessorSymbols: native ? new[] { "OS_MAC" } : Array.Empty<string>());
            var compilation = CSharpCompilation.Create("NativeShaParity_" + Guid.NewGuid(),
                new[] { "NativePhysicalGridStateContributor.cs", "MacNativeSha256.cs" }
                    .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file)), options))
                    .Append(CSharpSyntaxTree.ParseText(Fixture, options)),
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                    .Select(file => MetadataReference.CreateFromFile(file)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            using var bytes = new MemoryStream();
            var result = compilation.Emit(bytes);
            if (!result.Success) throw new InvalidOperationException(string.Join("; ", result.Diagnostics));
            Assembly.Load(bytes.ToArray()).GetType("ShaParityProbe")!.GetMethod("Run")!.Invoke(null, null);
        }
    }
}
