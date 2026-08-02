using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class HostNativeAuthorityContractTests
{
    internal static int RunCli()
    {
        try
        {
            ElementResourceSpawnUsesLifecycleCreateOnly();
            Console.WriteLine("PASS host-native ElementResource lifecycle contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host-native ElementResource lifecycle contract: " + error);
            return 1;
        }
    }

    internal static void ElementResourceSpawnUsesLifecycleCreateOnly()
    {
        LocalCorrelationFlowsOnlyThroughApprovedNativeCapture();
        PlannerCreatesExactLifecyclePayload();
        EvidenceAndAdmissionRejectNativeSpawnPayload();
        GatewayAndObservationUseFrozenLifecycleRegistration();
        LifecycleMaterializerOwnsElementResourceCreation();
        IncubationAndBuildKeepTheirOwnCommandPlanes();
        ProductionSourcesRemainReleaseIndependent();
    }

    private static void LocalCorrelationFlowsOnlyThroughApprovedNativeCapture()
    {
        CaptureRequiresBoundLocalCorrelation();
        EvidenceAndObservationPreserveCaptureCorrelation();
        GatewayRejectsCorrelationMismatchBeforePublication();
    }

    private static void CaptureRequiresBoundLocalCorrelation()
    {
        string source = Source(
            "Multiplayer/GameBridge/World/HostNativeObservationCapture.cs");
        string correlation = Type(source, "HostNativeLocalCorrelation");
        string capture = Type(source, "HostNativeObservationCapture");

        RequireOrdered(correlation,
            "public const int MaximumLength = 256;",
            "public string Value { get; }",
            "if (string.IsNullOrWhiteSpace(value))",
            "if (value.Length > MaximumLength)",
            "Value = value;");
        RequireOrdered(Constructor(capture, "HostNativeObservationCapture"),
            "HostNativeLocalCorrelation correlation)",
            "Correlation = correlation",
            "?? throw new ArgumentNullException(nameof(correlation));");
    }

    private static void EvidenceAndObservationPreserveCaptureCorrelation()
    {
        string admission = Source(
            "Multiplayer/Host/Admission/HostNativeAuthorityAdmission.cs");
        string evidence = Type(admission, "HostNativeCaptureEvidence");
        string observation = Source(
            "Multiplayer/GameBridge/World/HostNativeObservation.cs");
        string nativeObservation = Type(observation, "HostNativeObservation");
        string prepared = Type(observation, "HostNativePreparedCommand");
        string port = Type(observation, "HostNativeObservationPort");

        Require(evidence,
            "internal HostNativeLocalCorrelation Correlation => _capture.Correlation;");
        RequireOrdered(Method(evidence, "CreateObservation"),
            "EntityLifecycleCommand lifecycle => new HostNativeSpawnObservation(",
            "_capture.Correlation,",
            "IncubationTransitionCommit incubation =>",
            "new HostNativeIncubationObservation(",
            "_capture.Correlation,");
        RequireOrdered(Constructor(nativeObservation, "HostNativeObservation"),
            "RandomStreamId randomStream,",
            "HostNativeLocalCorrelation correlation)",
            "RandomStream = randomStream",
            "Correlation = correlation",
            "?? throw new ArgumentNullException(nameof(correlation));");
        Require(nativeObservation,
            "public HostNativeLocalCorrelation Correlation { get; }");
        RequireOrdered(Constructor(prepared, "HostNativePreparedCommand"),
            "HostNativeAuthorityProof authorityProof,",
            "HostNativeLocalCorrelation correlation)",
            "AuthorityProof = authorityProof",
            "Correlation = correlation",
            "?? throw new ArgumentNullException(nameof(correlation));");
        Require(prepared,
            "public HostNativeLocalCorrelation Correlation { get; }");
        RequireOrdered(Method(port, "Observe"),
            "observation.RandomStream,",
            "observation.AuthorityProof,",
            "observation.Correlation));");
    }

    private static void GatewayRejectsCorrelationMismatchBeforePublication()
    {
        string source = Source("Multiplayer/Host/HostNativeAuthorityGateway.cs");
        string gateway = Type(source, "HostAuthorityCoordinator");
        string admit = Method(gateway, "AdmitLocked");
        string nativeCommand = Method(gateway, "CreateNativeCommand");
        string grant = Type(gateway, "NativeCaptureGrant");

        Require(grant,
            "internal HostNativeLocalCorrelation Correlation => _validation.Evidence.Correlation;");
        RequireOrdered(admit,
            "!grant.RandomStream.Equals(command.RandomStream)",
            "return Rejected(",
            "!string.Equals(",
            "command.Correlation.Value,",
            "grant.Correlation.Value,",
            "StringComparison.Ordinal)",
            "return Rejected(",
            "ValidateNativePrepared(command.Command, grant.Plan)",
            "CreateNativeCommand(",
            "encoded, grant.Allocation, grant.Correlation)",
            "PublishCommandPlan(");
        RequireOrdered(nativeCommand,
            "HostNativeLocalCorrelation correlation)",
            "LogicalPeerId.HostSystem,",
            "correlation.Value,",
            "encoded.Payload,");
        RequireAbsent(nativeCommand, "host-native:");
    }

    private static void PlannerCreatesExactLifecyclePayload()
    {
        string source = Source(
            "Multiplayer/Integration/Modules/World/ProductionHostNativeCommandPlanner.cs");
        string prepareSpawn = Method(
            Type(source, "ProductionHostNativeCommandPlanner"), "PrepareSpawn");
        RequireOrdered(prepareSpawn,
            "EntityLifecycleIdentity identity = Reserve(",
            "EntityFamily.ElementResource,",
            "var descriptor = new ElementResourceDescriptor(",
            "identity);",
            "return new HostNativeCapturePlan(new EntityLifecycleCommand(",
            "EntityLifecycleOperation.Create,",
            "identity,",
            "EntityLifecycleDescriptorPayloadCodec.EncodeElementResource(",
            "descriptor)));");
        RequireAbsent(prepareSpawn, "NativeSpawnCommit");
    }

    private static void EvidenceAndAdmissionRejectNativeSpawnPayload()
    {
        string source = Source(
            "Multiplayer/Host/Admission/HostNativeAuthorityAdmission.cs");
        string evidence = Type(source, "HostNativeCaptureEvidence");
        string validatePlan = Method(evidence, "ValidatePlan");
        RequireOrdered(validatePlan,
            "case HostNativeReceiverClassification.ElementResourceSpawn:",
            "if (plan.Commit is not EntityLifecycleCommand lifecycle)",
            "ValidateSpawnCommand(lifecycle, authority);",
            "return;",
            "case HostNativeReceiverClassification.IncubationStateMachine:",
            "if (plan.Commit is not IncubationTransitionCommit incubation)",
            "ValidateIncubationCommit(incubation, authority);");
        RequireAbsent(validatePlan, "NativeSpawnCommit");

        LifecycleEvidenceUsesDescriptorIdentity(evidence);
        LifecycleObservationKeepsAuthorityContext(evidence);
    }

    private static void LifecycleEvidenceUsesDescriptorIdentity(string evidence)
    {
        string validateLifecycle = Method(
            evidence, "ValidateSpawnCommand");
        RequireOrdered(validateLifecycle,
            "command.Operation != EntityLifecycleOperation.Create",
            "command.Identity.Descriptor.Family",
            "!= EntityFamily.ElementResource",
            "ValidateAuthorityContext(authority);",
            "ElementResourceDescriptor resource;",
            "EntityLifecycleDescriptorPayloadCodec.DecodeElementResource(",
            "command.DescriptorPayload, command.Identity",
            "EntityLifecycleIdentity identity = command.Identity;",
            "identity.Descriptor.WorldId != _spawn.WorldId",
            "identity.Descriptor.PrefabHash != _spawn.ElementHash");
        RequireAbsent(validateLifecycle, "NativeSpawnCommit");
    }

    private static void LifecycleObservationKeepsAuthorityContext(string evidence)
    {
        string observation = Method(evidence, "CreateObservation");
        RequireOrdered(observation,
            "HostNativeAuthorityContext authority,",
            "EntityLifecycleCommand lifecycle =>",
            "new HostNativeSpawnObservation(",
            "authority.AuthorityProof,",
            "authority.CausalTicket,",
            "authority.RandomStream,",
            "_capture.Correlation,",
            "lifecycle)",
            "IncubationTransitionCommit incubation =>",
            "new HostNativeIncubationObservation(",
            "authority.AuthorityProof, _capture.Correlation, incubation)");
        RequireAbsent(observation, "NativeSpawnCommit");

        string validateAuthority = Method(evidence, "ValidateAuthorityContext");
        RequireOrdered(validateAuthority,
            "HostNativeAuthorityProof proof = authority.AuthorityProof;",
            "HostCausalTicket ticket = authority.CausalTicket;",
            "proof.CanonicalGeneration != ticket.Generation",
            "proof.Tick != ticket.Tick",
            "proof.AuthoritySequence != ticket.Sequence");
        RequireOrdered(Method(evidence, "ValidateIncubationAuthority"),
            "!commit.CausalTicket.Equals(authority.CausalTicket)",
            "!commit.RandomStream.Equals(authority.RandomStream)",
            "ValidateAuthorityContext(authority);");
        RequireAbsent(validateAuthority, "NativeSpawnCommit");
    }

    private static void GatewayAndObservationUseFrozenLifecycleRegistration()
    {
        string source = Source(
            "Multiplayer/GameBridge/World/HostNativeObservation.cs");
        string spawn = Type(source, "HostNativeSpawnObservation");
        RequireOrdered(Constructor(spawn, "HostNativeSpawnObservation"),
            "HostNativeAuthorityProof authorityProof,",
            "HostCausalTicket causalTicket,",
            "RandomStreamId randomStream,",
            "HostNativeLocalCorrelation correlation,",
            "EntityLifecycleCommand command)",
            ": base(authorityProof, causalTicket, randomStream, correlation)",
            "Command = command ?? throw new ArgumentNullException(nameof(command));",
            "if (command.Operation != EntityLifecycleOperation.Create",
            "|| command.Identity.Descriptor.Family",
            "!= EntityFamily.ElementResource)");

        string observe = Method(Type(source, "HostNativeObservationPort"), "Observe");
        RequireOrdered(observe,
            "HostNativeSpawnObservation spawn => PrepareSpawn(spawn.Command),",
            "HostNativeIncubationObservation incubation => new PreparedCommand(",
            "WorldContractIds.IncubationTransitionCommit,");
        string prepareSpawn = Method(Type(source, "HostNativeObservationPort"),
            "PrepareSpawn");
        RequireOrdered(prepareSpawn,
            "command.Identity.Descriptor.Family != EntityFamily.ElementResource",
            "return new PreparedCommand(",
            "EntityLifecycleContractIds.Command,",
            "command.Identity.ToTarget(),",
            "command);");
        RequireAbsent(observe, "NativeSpawnCommit");

        source = Source("Multiplayer/Host/HostNativeAuthorityGateway.cs");
        string route = Method(Type(source, "HostAuthorityCoordinator"),
            "ResolveNativeRoute");
        RequireOrdered(route,
            "case EntityLifecycleCommand lifecycle",
            "when lifecycle.Operation == EntityLifecycleOperation.Create",
            "&& lifecycle.Identity.Descriptor.Family",
            "== EntityFamily.ElementResource:",
            "return new NativeCaptureRoute(",
            "EntityLifecycleContractIds.Command,",
            "lifecycle.Identity.ToTarget());",
            "case IncubationTransitionCommit incubation:",
            "WorldContractIds.IncubationTransitionCommit,");
        RequireAbsent(route, "NativeSpawnCommit");

        string capture = Method(Type(source, "HostAuthorityCoordinator"),
            "PrepareNativeCapture");
        RequireOrdered(capture,
            "plan = _ports.Admission.NativeCapturePlanner.Prepare(",
            "evidence.ValidatePlan(plan, authority);",
            "return new NativeCaptureGrant(",
            "new NativeCaptureValidation(evidence, plan),");

        string complete = Method(Type(source, "HostAuthorityCoordinator"),
            "CompleteNativeCapture");
        RequireOrdered(complete,
            "grant.Evidence.CreateObservation(grant.Authority, grant.Plan)");
    }

    private static void LifecycleMaterializerOwnsElementResourceCreation()
    {
        string catalog = Source(
            "Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs");
        RequireOrdered(Method(Type(catalog, "EntityLifecycleExecutionCatalog"), "Register"),
            "new SyncRegistration<EntityLifecycleCommand, EntityLifecycleTarget>(",
            "new SyncRegistrationIdentity(",
            "EntityLifecycleContractIds.Command,",
            "CommandKind.EntityLifecycle,",
            "CommandScope.Entity),");

        string registry = Source(
            "Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs");
        RequireOrdered(Method(Type(registry, "EntityMaterializerRegistry"),
                "RegisterElementResource"),
            "IElementResourceNativeAdapter nativeAdapter",
            "new ElementResourceMaterializer(",
            "nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter)),",
            "_creation,",
            "_mutationGate);",
            "RegisterRoute(new ElementResourceRoute(materializer));");

        string native = Source(
            "Multiplayer/GameBridge/U59/World/U59NativeEventMaterializationPort.cs");
        Require(Type(native, "U59NativeEventMaterializationPort"),
            "IIncubationNativePort");
        RequireAbsent(native, "INativeSpawnMaterializationPort");
        RequireAbsent(native, "NativeSpawnCommit");
    }

    private static void IncubationAndBuildKeepTheirOwnCommandPlanes()
    {
        string planner = Source(
            "Multiplayer/Integration/Modules/World/ProductionHostNativeCommandPlanner.cs");
        RequireOrdered(Method(Type(planner, "ProductionHostNativeCommandPlanner"),
                "PrepareIncubation"),
            "PendingIncubationTransition transition = CreateTransition(parameters);",
            "PendingIncubationRecord pending = parameters.Phase switch",
            "new IncubationTransitionCommit(",
            "return new HostNativeCapturePlan(commit);");

        string catalog = Source(
            "Multiplayer/GameBridge/World/WorldExecutionCatalog.cs");
        string register = Method(Type(catalog, "WorldExecutionCatalog"), "Register");
        string planning = Source("Multiplayer/GameBridge/World/WorldPlanning.cs");
        RequireAbsent(Type(planning, "WorldContractIds"), "NativeSpawnCommit");
        RequireAbsent(catalog, "NativeSpawnResolver");
        RequireAbsent(catalog, "NativeSpawnExecutor");
        RequireOrdered(register,
            "WorldContractIds.IncubationTransitionCommit, 2108, CommandScope.Building",
            "new WorldCommandCodec<IncubationTransitionCommit>()",
            "AuthorityPolicy.HostOnly",
            "new IncubationResolver(_nativeEventTargets)",
            "new IncubationExecutor(_incubation)");

        string build = Source("Multiplayer/GameBridge/Build/BuildingCommandExecutor.cs");
        RequireOrdered(Method(Type(build, "BuildingCommandExecutor"), "Execute"),
            "if (payload == null)",
            "if (resolvedTarget == null)",
            "if (context == null)",
            "_materializer.Materialize(payload)",
            "return CommandExecutionResult.Success;");
    }

    private static void ProductionSourcesRemainReleaseIndependent()
    {
        string[] paths =
        [
            "Multiplayer/Integration/Modules/World/ProductionHostNativeCommandPlanner.cs",
            "Multiplayer/Host/Admission/HostNativeAuthorityAdmission.cs",
            "Multiplayer/GameBridge/World/HostNativeObservation.cs",
            "Multiplayer/Host/HostNativeAuthorityGateway.cs",
            "Multiplayer/GameBridge/World/WorldExecutionCatalog.cs",
            "Multiplayer/GameBridge/U59/World/U59NativeEventMaterializationPort.cs",
            "Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs"
        ];
        foreach (string path in paths)
        {
            string source = Source(path);
            RequireAbsent(source, "DebugTools");
            RequireAbsent(source, "AgentBridge");
        }
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("host-native source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(Directory.GetCurrentDirectory());
             current != null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "ONI_Together.sln")))
                return current.FullName;
        }
        throw new DirectoryNotFoundException("ONI_Together repository root not found");
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(
        string type, string methodName, string? firstParameterType = null)
    {
        MethodDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == methodName
                && (firstParameterType == null
                    || (method.ParameterList.Parameters.Count > 0
                        && method.ParameterList.Parameters[0].Type?.ToString()
                            == firstParameterType)))
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException(
                $"expected one {methodName} method, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    private static string Constructor(string type, string typeName)
    {
        ConstructorDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Where(constructor => constructor.Identifier.ValueText == typeName)
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException(
                $"expected one {typeName} constructor, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int offset = 0;
        foreach (string token in tokens)
        {
            int index = source.IndexOf(token, offset, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "missing or reordered source contract: " + token);
            offset = index + token.Length;
        }
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "missing source contract: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "forbidden source contract: " + token);
    }
}
