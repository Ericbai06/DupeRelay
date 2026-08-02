using System.Reflection;
using System.Runtime.Loader;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.U59.World;

namespace ONI_Together.HeadlessTests;

public static class SyncPatchRegistryIntegrationContractTests
{
    public static bool SyncPatchRegistryIntegrationIsWired(string root, out string failure)
    {
        try
        {
            LoadU59Abi(root);
            object catalog = Invoke<object>(
                "ONI_Together.Multiplayer.GameBridge.U59.Harmony.U59HarmonyTargetCatalog", "Create");
            ToolHarmonyIngressBindings tools = Invoke<ToolHarmonyIngressBindings>(
                "ONI_Together.Multiplayer.GameBridge.U59.Composition.U59ProductionIngressCatalog", "BindTools", catalog);
            SocialHarmonyIngressBindings social = Invoke<SocialHarmonyIngressBindings>(
                "ONI_Together.Multiplayer.GameBridge.U59.Composition.U59ProductionIngressCatalog", "BindSocial", catalog);
            WorldHarmonyIngressBindings world = Invoke<WorldHarmonyIngressBindings>(
                "ONI_Together.Multiplayer.GameBridge.U59.World.U59WorldIngressCatalog", "Bind", catalog);
            SyncPatchRegistry registry = Invoke<SyncPatchRegistry>(
                "ONI_Together.Multiplayer.GameBridge.U59.Composition.U59SyncPatchRegistryFactory", "Create", tools, social, world);

            Require(registry.Registrations.Count == 69, "U59 factory did not freeze all 69 ingress bindings.");
            SyncMethodRegistration[] methods = registry.Registrations.OfType<SyncMethodRegistration>().ToArray();
            Require(methods.Length == 69, "U59 registry contains a non-method ingress registration.");
            SyncMethodRegistration[] observations = methods.Where(item => item.Mode is SyncMethodRegistrationMode.HostNativeObservation).ToArray();
            Require(observations.Length == 2, "U59 registry must contain exactly two host-native observations.");
            Require(observations.All(item => item.Mode is SyncMethodRegistrationMode.HostNativeObservation),
                "Host-native observation carried a proposal route.");
            Require(observations.Select(item => ((SyncMethodRegistrationMode.HostNativeObservation)item.Mode)
                    .ExecutionRegistrationId.Value)
                .OrderBy(value => value, StringComparer.Ordinal)
                .SequenceEqual(new[] { "world.incubation-transition.commit.v1", "world.incubation-transition.commit.v1" }),
                "Observation execution id drifted from the exact U59 contract.");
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

    private static void LoadU59Abi(string root)
    {
        string projectRoot = Directory.Exists(Path.Combine(root, "PublicisedAssembly"))
            ? root
            : Path.Combine(root, "ONI_Together");
        string directory = Path.Combine(projectRoot, "PublicisedAssembly");
        string path = Path.Combine(directory, "Assembly-CSharp_public.dll");
        if (!File.Exists(path)) throw new InvalidOperationException("U59 publicized assembly is unavailable.");
        string managed = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData), "Steam", "steamapps", "common",
            "OxygenNotIncluded", "OxygenNotIncluded.app", "Contents", "Resources", "Data", "Managed");
        if (!Directory.Exists(managed))
            throw new InvalidOperationException("Installed U59 managed runtime is unavailable.");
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
