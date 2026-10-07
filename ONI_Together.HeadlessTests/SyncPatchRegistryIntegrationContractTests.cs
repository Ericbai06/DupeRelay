using System.Reflection;
using System.Runtime.Loader;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.Native.World;

namespace ONI_Together.HeadlessTests;

public static class SyncPatchRegistryIntegrationContractTests
{
    public static bool SyncPatchRegistryIntegrationIsWired(string root, out string failure)
    {
        try
        {
            LoadNativeAbi(root);
            object catalog = Invoke<object>(
                "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyTargetCatalog", "Create");
            ToolHarmonyIngressBindings tools = Invoke<ToolHarmonyIngressBindings>(
                "ONI_Together.Multiplayer.GameBridge.Native.Composition.NativeProductionIngressCatalog", "BindTools", catalog);
            SocialHarmonyIngressBindings social = Invoke<SocialHarmonyIngressBindings>(
                "ONI_Together.Multiplayer.GameBridge.Native.Composition.NativeProductionIngressCatalog", "BindSocial", catalog);
            WorldHarmonyIngressBindings world = Invoke<WorldHarmonyIngressBindings>(
                "ONI_Together.Multiplayer.GameBridge.Native.World.NativeWorldIngressCatalog", "Bind", catalog);
            SyncPatchRegistry registry = Invoke<SyncPatchRegistry>(
                "ONI_Together.Multiplayer.GameBridge.Native.Composition.NativeSyncPatchRegistryFactory", "Create", tools, social, world);

            Require(registry.Registrations.Count == 84,
                "Native factory did not freeze all 84 ingress bindings; actual "
                + registry.Registrations.Count + ".");
            SyncMethodRegistration[] methods = registry.Registrations.OfType<SyncMethodRegistration>().ToArray();
            Require(methods.Length == 84, "Native registry contains a non-method ingress registration.");
            HarmonyIngressBinding assignment = world.Require("world.assignment.change");
            Require(assignment.Descriptor.DeclaringTypeName == "AssignableSideScreen"
                && assignment.Descriptor.MethodName == "ChangeAssignment"
                && assignment.Descriptor.ReturnTypeName == "System.Void"
                && assignment.Descriptor.ParameterTypeNames.SequenceEqual(new[] { "IAssignableIdentity" }),
                "Assignment UI binding lost its exact native mutation boundary.");
            Require(registry.TryGet(assignment.Descriptor.BindingKey, out ISyncPatchRegistration assignmentRegistration)
                && assignmentRegistration is SyncMethodRegistration { Mode: SyncMethodRegistrationMode.ClientProposal },
                "Assignment UI has no frozen client-proposal handler.");
            var assignmentRoutes = ((SyncMethodRegistrationMode.ClientProposal)
                ((SyncMethodRegistration)assignmentRegistration).Mode).Routes;
            Require(assignmentRoutes.Count == 1
                && assignmentRoutes.Single().ProposalRegistryId.Equals(WorldContractIds.AssignmentProposal)
                && assignmentRoutes.Single().ExecutionRegistrationId.Equals(WorldContractIds.AssignmentCommit),
                "Assignment UI changed its exact v1 proposal/commit handler.");
            foreach (string id in new[] { "world.config.uproot", "world.config.uproot-cancel", "world.config.receptacle-order", "world.config.plantable-order", "world.config.receptacle-cancel", "world.config.recipe-queue", "world.config.recipe-increment", "world.config.recipe-decrement",
                "world.config.filter-click", "world.config.filter-set", "world.config.mask-initial-request", "world.config.mask-initial-none", "world.config.mask-regular-request", "world.config.mask-request", "world.config.mask-cancel" })
            {
                HarmonyIngressBinding input = world.Require(id);
                Require(registry.TryGet(input.Descriptor.BindingKey, out ISyncPatchRegistration registration)
                    && registration is SyncMethodRegistration { Mode: SyncMethodRegistrationMode.ClientProposal },
                    "Ordinary survival input has no frozen client proposal route: " + id);
                var routes = ((SyncMethodRegistrationMode.ClientProposal)((SyncMethodRegistration)registration).Mode).Routes;
                Require(routes.Count == 1 && routes.Single().ProposalRegistryId.Equals(WorldContractIds.BuildingConfigProposal)
                    && routes.Single().ExecutionRegistrationId.Equals(WorldContractIds.BuildingConfigCommit),
                    "Ordinary survival input changed v1 building configuration route: " + id);
            }
            (string Id, string Owner, string Method, string[] Parameters)[] filterDockInputs =
            [
                ("world.config.filter-click", "FilterSideScreen", "ItemRowClicked", ["SingleItemSelectionRow"]),
                ("world.config.filter-set", "Filterable", "set_SelectedTag", ["Tag"]),
                ("world.config.mask-initial-request", "SuitLockerSideScreen", "<SetTarget>b__11_0", []),
                ("world.config.mask-initial-none", "SuitLockerSideScreen", "<SetTarget>b__11_1", []),
                ("world.config.mask-regular-request", "SuitLockerSideScreen", "<SetTarget>b__11_2", []),
                ("world.config.mask-request", "SuitLocker", "ConfigRequestSuit", []),
                ("world.config.mask-cancel", "SuitLocker", "ConfigNoSuit", [])
            ];
            foreach (var expected in filterDockInputs)
            {
                SyncMethodDescriptor descriptor = world.Require(expected.Id).Descriptor;
                Require(descriptor.DeclaringTypeName == expected.Owner
                    && descriptor.MethodName == expected.Method
                    && descriptor.ReturnTypeName == "System.Void"
                    && descriptor.ParameterTypeNames.SequenceEqual(expected.Parameters),
                    "Filter/dock binding lost its exact native signature: " + expected.Id);
            }
            foreach (string id in new[] { "world.config.uproot", "world.config.uproot-cancel" })
            {
                SyncMethodDescriptor descriptor = world.Require(id).Descriptor;
                Require(descriptor.DeclaringTypeName == "Uprootable" && descriptor.ReturnTypeName == "System.Void"
                    && descriptor.MethodName == (id == "world.config.uproot" ? "MarkForUproot" : "OnClickCancelUproot")
                    && descriptor.ParameterTypeNames.SequenceEqual(id == "world.config.uproot" ? new[] { "System.Boolean" } : Array.Empty<string>()),
                    "Uproot binding lost its exact native mark/cancel shape: " + id);
            }
            HarmonyIngressBinding skillMastery = social.SkillMastery;
            Require(registry.TryGet(skillMastery.Descriptor.BindingKey, out ISyncPatchRegistration mastery)
                && mastery is SyncMethodRegistration { Mode: SyncMethodRegistrationMode.ClientProposal },
                "Native skill mastery ingress is missing its frozen client-proposal registration.");
            var masteryRoutes = ((SyncMethodRegistrationMode.ClientProposal)
                ((SyncMethodRegistration)mastery).Mode).Routes;
            Require(masteryRoutes.Count == 1
                && masteryRoutes.Single().ProposalRegistryId.Equals(SocialContractIds.SkillMasteryProposal)
                && masteryRoutes.Single().ExecutionRegistrationId.Equals(SocialContractIds.SkillMasteryCommit),
                "Native skill mastery ingress changed its exact typed proposal/commit route.");
            SyncMethodRegistration[] observations = methods.Where(item => item.Mode is SyncMethodRegistrationMode.HostNativeObservation).ToArray();
            Require(observations.Length == 2, "Native registry must contain exactly two host-native observations.");
            Require(observations.All(item => item.Mode is SyncMethodRegistrationMode.HostNativeObservation),
                "Host-native observation carried a proposal route.");
            Require(observations.Select(item => ((SyncMethodRegistrationMode.HostNativeObservation)item.Mode)
                    .ExecutionRegistrationId.Value)
                .OrderBy(value => value, StringComparer.Ordinal)
                .SequenceEqual(new[] { "world.incubation-transition.commit.v1", "world.incubation-transition.commit.v1" }),
                "Observation execution id drifted from the exact Native contract.");
            Require(methods.Where(item => item.Mode is SyncMethodRegistrationMode.ClientProposal)
                .All(item => ((SyncMethodRegistrationMode.ClientProposal)item.Mode).Routes.Count > 0),
                "Client-proposal ingress was frozen without a route.");

            HarmonyIngressBinding proposalIngress = tools.Bindings.First();
        HarmonyIngressBinding[] observationIngresses = world.Bindings
            .Where(item => item.Mode == HarmonyIngressMode.HostNativeObservation)
            .ToArray();
        Require(observationIngresses.Length == 2,
            "world observation binding count must match registered observations");
        foreach (HarmonyIngressBinding observationIngress in observationIngresses)
            VerifyFrozenBridgeRoutes(registry, proposalIngress, observationIngress);
            failure = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            failure = exception.GetBaseException().Message;
            return false;
        }
    }

    private static void VerifyFrozenBridgeRoutes(SyncPatchRegistry registry,
        HarmonyIngressBinding proposalIngress, HarmonyIngressBinding observationIngress)
    {
        Require(registry.TryGet(proposalIngress.Descriptor.BindingKey, out ISyncPatchRegistration proposal)
            && proposal is SyncMethodRegistration { Mode: SyncMethodRegistrationMode.ClientProposal },
            "Client proposal ingress did not resolve to its frozen typed route.");
        Require(registry.TryGet(observationIngress.Descriptor.BindingKey, out ISyncPatchRegistration observation)
            && observation is SyncMethodRegistration { Mode: SyncMethodRegistrationMode.HostNativeObservation },
            "Host observation ingress did not resolve to its frozen typed route.");
        var actualProposal = (SyncMethodRegistrationMode.ClientProposal)((SyncMethodRegistration)proposal).Mode;
        Require(actualProposal.Routes.Any(route => route.ProposalRegistryId.Equals(proposalIngress.Routes.Single().ProposalId)
            && route.ExecutionRegistrationId.Equals(proposalIngress.Routes.Single().ExecutionRegistrationId)),
            "Frozen client bridge route changed its exact execution id.");
        var actualObservation = (SyncMethodRegistrationMode.HostNativeObservation)((SyncMethodRegistration)observation).Mode;
        Require(actualObservation.ExecutionRegistrationId.Equals(observationIngress.ObservationExecutionRegistrationId),
            "Frozen observation bridge route changed its exact execution id.");
    }

    private static T Invoke<T>(string typeName, string methodName, params object[] arguments)
    {
        Type type = typeof(SyncPatchRegistry).Assembly.GetType(typeName, throwOnError: true)!;
        MethodInfo method = type.GetMethod(methodName,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        return (T)(method.Invoke(null, arguments) ?? throw new InvalidOperationException("Production factory returned null."));
    }

    private static void LoadNativeAbi(string root)
    {
        string projectRoot = Directory.Exists(Path.Combine(root, "PublicisedAssembly"))
            ? root
            : Path.Combine(root, "ONI_Together");
        string directory = Path.Combine(projectRoot, "PublicisedAssembly");
        string path = Path.Combine(directory, "Assembly-CSharp_public.dll");
        if (!File.Exists(path)) throw new InvalidOperationException("Native publicized assembly is unavailable.");
        string managed = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData), "Steam", "steamapps", "common",
            "OxygenNotIncluded", "OxygenNotIncluded.app", "Contents", "Resources", "Data", "Managed");
        if (!Directory.Exists(managed))
            throw new InvalidOperationException("Installed Native managed runtime is unavailable.");
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            string installed = Path.Combine(managed, name.Name + ".dll");
            if ((string.Equals(name.Name, "Assembly-CSharp", StringComparison.Ordinal)
                    || string.Equals(name.Name, "Assembly-CSharp-firstpass", StringComparison.Ordinal))
                && File.Exists(installed))
            {
                return Assembly.LoadFrom(installed);
            }
            string publicized = Path.Combine(directory, name.Name + "_public.dll");
            string ordinary = Path.Combine(directory, name.Name + ".dll");
            if (File.Exists(publicized)) return Assembly.LoadFrom(publicized);
            if (File.Exists(ordinary)) return Assembly.LoadFrom(ordinary);
            return File.Exists(installed) ? Assembly.LoadFrom(installed) : null;
        };
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
