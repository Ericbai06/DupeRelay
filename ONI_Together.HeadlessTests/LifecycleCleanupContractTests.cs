using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class LifecycleCleanupContractTests
{
    internal static void NativeCleanupIsFailClosedAndCanonical()
    {
        RegistryTransitionsBoundEntitiesExactlyOnce();
        SnapshotRestoreCannotRetireUnboundEntities();
        NativeCleanupUsesExactTwoPhaseLifecycle();
        NativeCleanupRejectsStaleIdentityAndInstallsAllPhases();
        ExplicitDestructionUsesTheSameLifecycleSeam();
        TombstonesCloseLookupAndContributeToCanonicalState();
    }

    private static void RegistryTransitionsBoundEntitiesExactlyOnce()
    {
        string source = Source(
            "Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        string begin = Method(source, "LifecycleRegistry", "BeginNativeCleanup");
        string complete = Method(
            source, "LifecycleRegistry", "CompleteNativeCleanup");

        RequireOrdered(begin,
            "Entry entry = Require(identity);",
            "entry.State == LifecycleState.Retired",
            "entry.State == LifecycleState.Tombstoned",
            "entry.State != LifecycleState.Bound",
            "entry.State = LifecycleState.Retired",
            "LifecycleEventKind.Retired");
        RequireOrdered(complete,
            "Entry entry = Require(identity);",
            "entry.State == LifecycleState.Tombstoned",
            "entry.State != LifecycleState.Retired",
            "entry.State = LifecycleState.Tombstoned",
            "LifecycleEventKind.Tombstoned");
    }

    private static void SnapshotRestoreCannotRetireUnboundEntities()
    {
        string source = Source(
            "Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        string restore = Method(source, "LifecycleRegistry", "RestoreSnapshot");
        string begin = Method(source, "LifecycleRegistry", "BeginNativeCleanup");

        RequireOrdered(restore,
            "State = item.State == LifecycleState.Bound",
            "? LifecycleState.Allocated",
            "RequiresNativeRestoreBinding = item.State == LifecycleState.Bound");
        Require(begin, "entry.State != LifecycleState.Bound");
        Require(begin, "throw new InvalidOperationException");
        RequireAbsent(begin, "LifecycleState.Allocated");
        RequireAbsent(begin, "RequiresNativeRestoreBinding = false");
    }

    private static void NativeCleanupUsesExactTwoPhaseLifecycle()
    {
        string adapter = Source(
            "Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        string prefix = Method(
            adapter, "NativeLifecyclePatchAdapter", "OnCleanUpPrefix");
        string postfix = Method(
            adapter, "NativeLifecyclePatchAdapter", "OnCleanUpPostfix");
        string finalizer = Method(
            adapter, "NativeLifecyclePatchAdapter", "OnCleanUpFinalizer");
        string start = Method(
            adapter, "NativeLifecyclePatchAdapter", "ObserveCleanupStart");
        string observe = Method(
            adapter, "NativeLifecyclePatchAdapter", "Observe");
        string complete = Method(
            adapter, "NativeLifecyclePatchAdapter", "CompleteCleanup");

        Require(prefix, "out NativeCleanupLease __state");
        Require(prefix, "ObserveCleanupStart(");
        Require(prefix, "new NativeCleanupLease(identity)");
        RequireOrdered(observe,
            "NativeLifecycleObservationKind.CleanedUp",
            "TryGetExactIdentity(",
            "_observations.Record(");
        RequireAbsent(observe, "_nativeTargets.Forget(");
        RequireOrdered(start,
            "Observe(",
            "_lifecycles.BeginNativeCleanup(identity)",
            "_nativeTargets.Forget(identity)");
        Require(postfix, "CompleteCleanup(__state)");
        Require(finalizer, "CompleteCleanup(__state)");
        RequireAbsent(finalizer, "__exception == null");
        Require(complete, "_lifecycles.CompleteNativeCleanup(");
    }

    private static void NativeCleanupRejectsStaleIdentityAndInstallsAllPhases()
    {
        string adapter = Source(
            "Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        string bootstrap = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        string exactIdentity = Method(
            adapter, "NativeLifecyclePatchAdapter", "TryGetExactIdentity");

        RequireOrdered(exactIdentity,
            "TryGetBindingExpectation(",
            "expected.Revision != revision",
            "expected.WorldId != worldId",
            "expected.PrefabHash != prefabHash",
            "throw new InvalidOperationException");
        Require(bootstrap, "nameof(NativeLifecyclePatchAdapter.OnCleanUpPrefix)");
        Require(bootstrap, "nameof(NativeLifecyclePatchAdapter.OnCleanUpPostfix)");
        Require(bootstrap, "nameof(NativeLifecyclePatchAdapter.OnCleanUpFinalizer)");
    }

    private static void ExplicitDestructionUsesTheSameLifecycleSeam()
    {
        string source = Source(
            "Multiplayer/GameBridge/Entity/NativeMaterializers.cs");
        string destroy = Method(source, "DestructionCoordinator", "Destroy");

        RequireOrdered(destroy,
            "_lifecycles.BeginNativeCleanup(identity)",
            "_nativeAdapter.Destroy(target);",
            "_lifecycles.CompleteNativeCleanup(identity);");
        RequireAbsent(destroy, ".Retire(");
        RequireAbsent(destroy, ".Tombstone(");
    }

    private static void TombstonesCloseLookupAndContributeToCanonicalState()
    {
        string registry = Source(
            "Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        string lookup = Method(
            registry, "LifecycleRegistry", "Lookup", "SyncTargetId");
        string hash = Source(
            "Multiplayer/GameBridge/Simulation/LifecycleStateHashContributor.cs");
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");

        Require(registry, "Tombstoned = 4");
        RequireOrdered(lookup,
            "entry.State == LifecycleState.Tombstoned",
            "IdentityLookupStatus.Tombstoned",
            "entry.State == LifecycleState.Bound",
            "IdentityLookupResult.Found");
        Require(hash, "writer.Write((int)entry.State);");
        Require(hash, "LifecycleRegistrySnapshot snapshot = _lifecycles.CaptureSnapshot();");
        Require(runtime, "new LifecycleStateHashContributor(_lifecycles)");
    }

    private static string Method(
        string source,
        string typeName,
        string methodName,
        string? firstParameterType = null)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        TypeDeclarationSyntax type = root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName);
        MethodDeclarationSyntax[] methods = type.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(node => node.Identifier.ValueText == methodName
                && (firstParameterType == null
                    || (node.ParameterList.Parameters.Count > 0
                        && node.ParameterList.Parameters[0].Type?.ToString()
                            == firstParameterType)))
            .ToArray();
        if (methods.Length != 1)
            throw new InvalidOperationException(
                $"expected one {methodName} method, found {methods.Length}");
        return methods[0].ToFullString();
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "lifecycle cleanup contract source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "lifecycle cleanup contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "lifecycle cleanup contract forbids: " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "lifecycle cleanup contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
