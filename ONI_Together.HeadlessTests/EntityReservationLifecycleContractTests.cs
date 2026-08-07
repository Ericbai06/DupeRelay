using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class EntityReservationLifecycleContractTests
{
    internal static void ReservationsAreObservedByTheLifecycleRegistry()
    {
        RegistryOwnsTheReservationObserver();
        ReserveAlwaysCarriesTheBoundObserver();
        ReservationTerminalsDriveLifecycleTerminals();
        ProductionPlannersUseTheObservedPort();
    }

    private static void RegistryOwnsTheReservationObserver()
    {
        string source = Source(
            "Multiplayer/GameBridge/Entity/LifecycleRegistry.cs");
        TypeDeclarationSyntax registry = Type(source, "LifecycleRegistry");
        string create = Method(registry, "CreateIdentityReservationPort");
        string commit = Method(registry, "OnCommitAfterJournalAppend");
        string abort = Method(registry, "OnAbortBeforePublication");
        string poison = Method(registry, "OnPoisonAfterPublicationFailure");

        Require(registry.BaseList?.ToFullString() ?? string.Empty,
            "IEntityIdentityReservationLifecycleObserver");
        RequireOrdered(create,
            "RequireOperational();",
            "new EntityIdentityReservationPort(_allocator, this)");
        RequireOrdered(commit,
            "foreach (EntityLifecycleIdentity identity in identities)",
            "AdmitCreation(identity)");
        RequireAbsent(abort, "Admit(");
        RequireAbsent(abort, "AdmitCreation(");
        Require(poison, "_poisoned = true;");
        Require(Method(registry, "RequireOperational"), "if (_poisoned)");
    }

    private static void ReserveAlwaysCarriesTheBoundObserver()
    {
        string source = Source(
            "Multiplayer/GameBridge/Entity/EntityIdentityReservation.cs");
        TypeDeclarationSyntax contract = Type(
            source, "IEntityIdentityReservationPort");
        TypeDeclarationSyntax port = Type(source, "EntityIdentityReservationPort");
        string constructor = Constructor(port, "EntityIdentityReservationPort");
        string reserve = Method(port, "Reserve");

        RequireAbsent(contract.ToFullString(), "ReserveObserved");
        Require(port.ToFullString(),
            "IEntityIdentityReservationLifecycleObserver _observer");
        RequireOrdered(constructor,
            "IEntityIdentityReservationLifecycleObserver observer",
            "_observer = observer",
            "ArgumentNullException(nameof(observer))");
        RequireOrdered(reserve,
            "reservations.ReserveAndRegister(",
            "_allocator.Reserve(descriptors, _observer)");
        RequireAbsent(port.ToFullString(), "ReserveCore");
        RequireAbsent(port.ToFullString(), "ReserveObserved");
    }

    private static void ReservationTerminalsDriveLifecycleTerminals()
    {
        string source = Source(
            "Multiplayer/GameBridge/Entity/EntityIdentityReservation.cs");
        TypeDeclarationSyntax reservation = Type(
            source, "EntityIdentityReservation");
        string constructor = Constructor(
            reservation, "EntityIdentityReservation");
        string abort = Method(reservation, "AbortBeforePublication");
        string commit = Method(reservation, "CommitAfterJournalAppend");
        string poison = Method(reservation, "PoisonAfterPublicationFailure");

        RequireOrdered(constructor,
            "IEntityIdentityReservationLifecycleObserver observer",
            "_observer = observer",
            "ArgumentNullException(nameof(observer))");
        RequireOrdered(abort,
            "RequirePending();",
            "_allocator.Abort(this);",
            "_state = ReservationState.Aborted;",
            "_observer.OnAbortBeforePublication(Identities);");
        RequireAbsent(abort, "OnCommitAfterJournalAppend");
        RequireOrdered(commit,
            "RequirePending();",
            "_allocator.Commit(this, checked(ReservedFrontier + _identities.Length));",
            "_state = ReservationState.Committed;",
            "_observer.OnCommitAfterJournalAppend(Identities);");
        RequireOrdered(poison,
            "_allocator.Poison(this);",
            "_allocator.PoisonCommitted(this);",
            "_state = ReservationState.Poisoned;",
            "_observer.OnPoisonAfterPublicationFailure(Identities);");
        RequireAbsent(reservation.ToFullString(), "_observer?.");
    }

    private static void ProductionPlannersUseTheObservedPort()
    {
        string buildSource = Source(
            "Multiplayer/GameBridge/Build/BuildPlanning.cs");
        TypeDeclarationSyntax buildingPort = Type(
            buildSource, "BuildingIdentityReservationPort");
        string buildingReserve = Method(buildingPort, "Reserve");
        string nativeSource = Source(
            "Multiplayer/Integration/Modules/World/ProductionHostNativeCommandPlanner.cs");
        TypeDeclarationSyntax nativePlanner = Type(
            nativeSource, "ProductionHostNativeCommandPlanner");
        string nativeReserve = Method(nativePlanner, "Reserve");
        string composition = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs");

        Require(buildingPort.ToFullString(),
            "IEntityIdentityReservationPort _reservations");
        Require(buildingReserve, "_reservations.Reserve(descriptors, reservations)");
        RequireAbsent(buildingPort.ToFullString(), "new EntityIdAllocator");
        Require(nativePlanner.ToFullString(),
            "IEntityIdentityReservationPort _identities");
        Require(nativeReserve, "_identities.Reserve(");
        RequireAbsent(nativePlanner.ToFullString(), "new EntityIdAllocator");
        RequireOrdered(composition,
            "new BuildingIdentityReservationPort(",
            "entities.Lifecycles.CreateIdentityReservationPort())");
    }

    private static TypeDeclarationSyntax Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName);
    }

    private static string Method(
        TypeDeclarationSyntax type,
        string methodName)
        => type.Members
            .OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Constructor(
        TypeDeclarationSyntax type,
        string typeName)
        => type.Members
            .OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "entity reservation lifecycle source is missing: " + path);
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
                "entity reservation lifecycle contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "entity reservation lifecycle contract forbids: " + token);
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
                    "entity reservation lifecycle contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
