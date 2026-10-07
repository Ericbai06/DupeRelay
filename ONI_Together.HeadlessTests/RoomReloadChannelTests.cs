using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class RoomReloadChannelTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS authenticated multi-client room reload channel"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL room reload channel: " + error); return 1; }
    }

    internal static void Verify()
    {
        string directory = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together/Multiplayer/Integration/Transport");
        var sources = new[] { "NetworkRoomReloadChannel.cs", "NetworkRoomReloadChannel.Client.cs" }
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, file))))
            .Append(CSharpSyntaxTree.ParseText(RoomReloadChannelFixture.Source));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        string[] references = trusted.Concat(new[] { typeof(NetworkSessionTransportDirectory).Assembly.Location })
            .Distinct(StringComparer.Ordinal).ToArray();
        var compilation = CSharpCompilation.Create("RoomReloadChannel_" + Guid.NewGuid().ToString("N"),
            sources, references.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        if (!result.Success)
            throw new InvalidOperationException("Room reload channel fixture did not compile: "
                + string.Join("; ", result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        try
        {
            Assembly.Load(output.ToArray()).GetType("ONI_Together.Multiplayer.Integration.Transport.RoomReloadChannelFixtureRunner")!
                .GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }
}
