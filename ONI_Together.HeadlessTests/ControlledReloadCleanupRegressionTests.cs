using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ControlledReloadCleanupRegressionTests
{
    internal static void Verify()
    {
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/GameBridge/Native");
        string Method(string file, string name) => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(root, file))).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name).ToString();
        string load = Method("NativeWorldLoadOperationSlot.cs", "LoadSnapshotWorld");
        Require(load.IndexOf("NativeWorldReloadWindow.Enter()", StringComparison.Ordinal) >= 0
                && load.IndexOf("NativeWorldReloadWindow.Enter()", StringComparison.Ordinal)
                    < load.IndexOf("SaveLoader.LoadScene()", StringComparison.Ordinal),
            "the controlled native load must enter its reload window before destroying the outgoing scene");
        string spawn = Method("NativeWorldLifecycleAdapter.cs", "GameOnSpawnPostfix");
        Require(spawn.Contains("NativeWorldReloadWindow.Reset()", StringComparison.Ordinal),
            "the completed native spawn must close the controlled reload window");
        string fixture = Fixture.Replace("/* CLEANUP */",
                Method("NativeLifecyclePatchAdapter.cs", "OnCleanUpPrefix"), StringComparison.Ordinal)
            .Replace("/* TRANSIENT */", Method("NativeLifecyclePatchAdapter.cs", "ResetWorldTransientState"),
                StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("ControlledReloadCleanup_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(fixture), CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(root, "NativeWorldReloadWindow.cs"))) },
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "the actual cleanup/reload-window fixture did not compile: "
            + string.Join("; ", result.Diagnostics));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("CleanupProbe")!.GetMethod("Run")!.Invoke(null, null);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(error.InnerException.Message, error.InnerException);
        }
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using ONI_Together.Multiplayer.GameBridge.Native;
        public class KMonoBehaviour { public GameObject gameObject = new GameObject(); }
        public sealed class Game : KMonoBehaviour { }
        public sealed class DissolvingElementDiseaseEmitter : KMonoBehaviour { }
        public sealed class GameObject {
            public NativeIdentity Identity;
            public bool TryGetComponent(out NativeIdentity identity) { identity=Identity;return identity!=null; }
        }
        public sealed class EntityLifecycleIdentity { }
        public enum NativeLifecycleObservationKind { CleanedUp }
        public static class MultiplayerRuntimeBootstrap {
            public static void ResetSessionAfterWorldUnload() {
                CleanupProbe.SessionResets++;CleanupProbe.SessionOwnsGeneration=false;
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native {
            public sealed class NativeIdentity {
                public long NetId=1,LifecycleRevision=1;
                public static void ResetCraftViews()=>CleanupProbe.Transients.Add("identity");
            }
            public sealed class NativeLifecyclePatchAdapter {
                public sealed class NativeCleanupLease {
                    public NativeCleanupLease(EntityLifecycleIdentity identity) { }
                }
                private static readonly NativeLifecyclePatchAdapter Adapter = new NativeLifecyclePatchAdapter();
                private static NativeLifecyclePatchAdapter Installed()=>Adapter;
                private EntityLifecycleIdentity ObserveCleanupStart(KMonoBehaviour instance,
                    NativeIdentity identity,NativeLifecycleObservationKind kind) {
                    CleanupProbe.EntityRetirements++;return new EntityLifecycleIdentity();
                }
                /* CLEANUP */
                /* TRANSIENT */
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony {
            public static class NativeHarmonyBootstrap {
                public static void ResetTerminalWorldForNativeWorldLifecycle()=>CleanupProbe.Transients.Add("terminal");
            }
        }
        namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {
            public static class CanonicalSpawnClothesRefresh {
                public static void ResetWorld()=>CleanupProbe.Transients.Add("clothes");
            }
            public static class CanonicalElementChunkRegistration {
                public static void ResetWorld()=>CleanupProbe.Transients.Add("chunks");
            }
            public static class CanonicalDissolvingInputs {
                public static void ResetWorld()=>CleanupProbe.Transients.Add("dissolving");
                public static void Remove(DissolvingElementDiseaseEmitter emitter)=>CleanupProbe.EmitterRemovals++;
            }
            public static class CanonicalComponentLifecycle {
                public static void ResetWorld()=>CleanupProbe.Transients.Add("components");
            }
            public static class LoadedPrefabIdentity {
                public static void ResetWorld()=>CleanupProbe.Transients.Add("prefabs");
            }
        }
        public static class CleanupProbe {
            public static readonly List<string> Transients = new List<string>();
            public static int SessionResets,EntityRetirements,EmitterRemovals;
            public static bool SessionOwnsGeneration=true;
            public static void Run() {
                NativeWorldReloadWindow.Reset();
                NativeWorldReloadWindow.Enter();
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(new Game(),out var controlled);
                Require(controlled==null && SessionResets==0 && SessionOwnsGeneration,
                    "Game cleanup inside a controlled reload retired its session/generation");
                Require(Transients.SequenceEqual(new[]{"terminal","clothes","chunks","dissolving","components","prefabs","identity"}),
                    "controlled reload must still retire every outgoing-world transient owner");
                var entity = new KMonoBehaviour();entity.gameObject.Identity=new NativeIdentity();
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(entity,out var replacingEntity);
                Require(replacingEntity==null && EntityRetirements==0,
                    "outgoing objects must not retire identities already owned by the incoming snapshot");
                var emitter=new DissolvingElementDiseaseEmitter();emitter.gameObject.Identity=new NativeIdentity();
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(emitter,out var replacingEmitter);
                Require(replacingEmitter==null && EmitterRemovals==1 && EntityRetirements==0,
                    "reload must keep per-component transient removal without canonical entity retirement");
                NativeWorldReloadWindow.Enter();NativeWorldReloadWindow.Exit();
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(new Game(),out _);
                Require(SessionResets==0 && SessionOwnsGeneration,
                    "a nested reload must keep the session until the entire controlled window closes");
                NativeWorldReloadWindow.Exit();Transients.Clear();
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(new Game(),out var leaving);
                Require(leaving==null && SessionResets==1 && !SessionOwnsGeneration,
                    "genuine Game exit outside the reload window must still tear down its session");
                Require(Transients.SequenceEqual(new[]{"terminal","clothes","chunks","dissolving","components","prefabs","identity"}),
                    "normal Game exit must also retire outgoing-world transient state");
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(entity,out var destroyed);
                Require(destroyed!=null && EntityRetirements==1 && SessionResets==1,
                    "ordinary entity destruction must keep the canonical two-phase cleanup path");
                NativeLifecyclePatchAdapter.OnCleanUpPrefix(null,out var nothing);
                Require(nothing==null && SessionResets==1 && EntityRetirements==1,
                    "null cleanup must not create a session or entity retirement");
            }
            private static void Require(bool condition,string detail) {
                if(!condition)throw new InvalidOperationException(detail);
            }
        }
        """;
}
