using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the repair for the confirmed physical-state divergence.
/// </summary>
/// <remarks>
/// SimAndRenderScheduler.Schedule stamps each new entry with
/// StateMachineUpdater.GetFrameTime(rate, bucket.frame), which
/// UpdateBucketWithUpdater.Update spends once as a discount on that entry's
/// first step. The value is read off the group's nextUpdateIndex, which
/// advances with real elapsed frames during a world load, so two peers stamp
/// different discounts. For SIM_33ms the two possibilities are 1/60s apart,
/// GameClock is an ISim33ms updater, and TimeOfDay turns the clock into the
/// sunlight Game.UnsafeSim200ms hands the native simulation.
///
/// The tests execute the extracted prefix rather than reading its source: a
/// prefix that returned true, or set the wrong result, would still contain
/// every string a text assertion could look for.
/// </remarks>
internal static class CanonicalSchedulerOffsetRegressionTests
{
    private const string TargetId = "scheduler.frame-time";
    private const string PrefixName = "CanonicalSchedulerFrameTimePrefix";
    private const string WindowName = "CanonicalSessionWindow";
    private const string RefreshName = "RefreshCanonicalSessionWindow";

    internal static void Verify()
    {
        VerifyTargetIsBoundExactly();
        VerifyWindowFollowsLiveSessionStatus();
        VerifyTheWindowOpensBeforeEitherPeerLoadsItsWorld();
        VerifyPrefixSubstitutesTheCanonicalOffset();
    }

    private static void VerifyTargetIsBoundExactly()
    {
        string catalog = Text("Harmony/NativeHarmonyTargetCatalog.Abi.cs");
        Require(Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs").DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "RegisterInfrastructure"
                    && call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal)
                    && call.ArgumentList.ToString()
                        .Contains("Signature<StateMachineUpdater>(\"GetFrameTime\"", StringComparison.Ordinal)
                    && call.ArgumentList.ToString()
                        .Contains("typeof(UpdateRate), typeof(int)", StringComparison.Ordinal)),
            "the scheduler offset target does not bind GetFrameTime(UpdateRate, int) exactly");
        Require(catalog.Contains("RegisterInfrastructure", StringComparison.Ordinal),
            "the scheduler offset target must stay runtime infrastructure, not protocol surface");

        // The inventory count is what refused the first deployment of the
        // sunlight boundary: the manifest counted five infrastructure targets
        // while the catalog registered six, and the mod failed at startup
        // rather than at build. Both halves move together or neither does.
        string manifest = Path.Combine("Multiplayer/GameBridge/Native/Abi", "NativeGameAbiManifest.cs");
        string manifestText = File.ReadAllText(
            Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together", manifest));
        Require(manifestText.Contains("ExpectedInfrastructureTargetCount = 64", StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count the scheduler offset target");
        Require(manifestText.Contains("\"scheduler.frame-time\"", StringComparison.Ordinal)
                && manifestText.Contains(
                    "Native StateMachineUpdater.GetFrameTime infrastructure target is unavailable.",
                    StringComparison.Ordinal),
            "the manifest does not require the scheduler offset target by name");

        Require(Read("Harmony/NativeHarmonyBootstrap.cs").DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "PatchPrefix"
                    && call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(PrefixName, StringComparison.Ordinal)),
            "the canonical offset prefix is not installed on the scheduler target");
    }

    private static void VerifyWindowFollowsLiveSessionStatus()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        MethodDeclarationSyntax refresh = bootstrap.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == RefreshName);
        string body = refresh.ToString();
        Require(body.Contains("TryReadSessionActivation", StringComparison.Ordinal)
                && body.Contains("IsSessionUnderway", StringComparison.Ordinal),
            "the window is not derived from live session activation state");
        // The trap this replaced. A joiner binds its runtime role and then
        // loads the transferred world, but a host reloads its world first and
        // binds only once that world is up, so a role-bound window opens after
        // the host's GameClock has already taken a local offset -- leaving
        // exactly the asymmetry the repair exists to remove.
        Require(!body.Contains("IsRoleBound", StringComparison.Ordinal),
            "the window must not be gated on runtime role binding");

        // Both pumps, for different reasons. Game.Update does not run while a
        // world loads, and that load is where GameClock registers; SteamManager
        // .Update does not stop when the world does. Either alone leaves a
        // stretch where a registration takes the local offset.
        foreach (string caller in new[] { "GameUpdatePostfix", "SteamManagerUpdatePostfix" })
        {
            MethodDeclarationSyntax pump = bootstrap.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == caller);
            Require(pump.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.Expression.ToString() == RefreshName),
                caller + " does not refresh the canonical scheduler offset window");
        }

        // A latch here would be a per-process slot that a second session in the
        // same process inherits, which is the shape that has broken re-hosting
        // and re-joining before. Recomputing every frame means the window has
        // no reset for anyone to forget to call.
        ClassDeclarationSyntax window = WindowDeclaration();
        Require(!window.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(method => method.Identifier.ValueText == "Reset"),
            "the window must not carry a reset that a session teardown has to remember");
        Require(window.DescendantNodes().OfType<FieldDeclarationSyntax>().Count() == 1,
            "the window must hold nothing but the flag it recomputes");
    }

    private static void VerifyTheWindowOpensBeforeEitherPeerLoadsItsWorld()
    {
        string owner = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs"));
        int hostLoading = owner.IndexOf("SetState(SessionState.HostLoading", StringComparison.Ordinal);
        int hostLoad = owner.IndexOf("_worldLoads.Load(", StringComparison.Ordinal);
        Require(hostLoading > 0 && hostLoad > hostLoading,
            "the host reaches its native world load before it announces HostLoading");
        int clientJoining = owner.IndexOf("SetState(SessionState.ClientJoining", StringComparison.Ordinal);
        Require(clientJoining > 0,
            "the client no longer announces ClientJoining before its handshake");

        MethodInfo underway = CompileSessionPredicate();
        // Idle and Terminated are the two states with no attempt running.
        // Everything else -- both arming states, both loading states, both
        // live states -- must open the window, because the load that registers
        // GameClock happens inside them.
        foreach ((string name, bool expected) in new[]
                 {
                     ("Idle", false), ("HostArming", true), ("HostLoading", true),
                     ("HostLive", true), ("ClientJoining", true),
                     ("ClientLoading", true), ("ClientLive", true),
                     ("Terminated", false)
                 })
            Require((bool)underway.Invoke(null, [name])! == expected,
                "session state " + name + " gates the canonical offset window wrongly");
    }

    private static MethodInfo CompileSessionPredicate()
    {
        string contracts = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Runtime/SessionActivationContracts.cs"));
        SyntaxNode root = CSharpSyntaxTree.ParseText(contracts).GetRoot();
        EnumDeclarationSyntax states = root.DescendantNodes().OfType<EnumDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText == "SessionState");
        MethodDeclarationSyntax predicate = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "StateIsSessionUnderway");
        string source = "using System;" + states + "public class Probe {" + predicate
            + "public static bool Evaluate(string name)=>StateIsSessionUnderway("
            + "(SessionState)Enum.Parse(typeof(SessionState),name));}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("SessionUnderway_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "session state predicate extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    private static void VerifyPrefixSubstitutesTheCanonicalOffset()
    {
        MethodDeclarationSyntax prefix = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == PrefixName);
        MethodInfo evaluate = CompilePrefix(prefix);

        object[] insideSession = [true, 41f];
        Require(!(bool)evaluate.Invoke(null, insideSession)!,
            "a session still runs the game's own offset calculation");
        Require((float)insideSession[1] == 0f,
            "the canonical first-step offset is not zero");

        object[] outsideSession = [false, 41f];
        Require((bool)evaluate.Invoke(null, outsideSession)!,
            "single-player registration no longer reaches the game's calculation");
        Require((float)outsideSession[1] == 41f,
            "single-player registration had its offset overwritten");
    }

    private static MethodInfo CompilePrefix(MethodDeclarationSyntax prefix)
    {
        string source = "using System.Threading;" + WindowDeclaration()
            + "public class Probe {" + prefix
            + "public static bool Evaluate(bool inSession, ref float offset){"
            + WindowName + ".Set(inSession);"
            + "return " + PrefixName + "(ref offset);}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalSchedulerOffset_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "scheduler offset extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    private static ClassDeclarationSyntax WindowDeclaration()
        => Read("Simulation/" + WindowName + ".cs").DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText == WindowName);

    private static string Text(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative));

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(Text(relative)).GetRoot();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
