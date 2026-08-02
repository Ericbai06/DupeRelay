using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.U59.Abi;

namespace ONI_Together.Multiplayer.GameBridge.U59.Harmony
{
    public sealed partial class U59HarmonyTargetCatalog
    {
        public const string U59AssemblySha256 =
            U59GameAbiManifest.AssemblyCSharpSha256;

        private readonly Dictionary<string, NativeMethodSignature> _signatures =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, MethodInfo> _resolved =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, U59AbiTargetInventory> _inventories =
            new(StringComparer.Ordinal);
        private readonly HashSet<string> _ingressTargetIds =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, HarmonyIngressBinding> _bindings =
            new(StringComparer.Ordinal);
        private bool _frozen;

        public U59GameAbiManifest AbiManifest { get; private set; }

        private U59HarmonyTargetCatalog() { }

        public static U59HarmonyTargetCatalog Create()
        {
            ValidateU59AssemblyFingerprint();
            var catalog = new U59HarmonyTargetCatalog();
            catalog.RegisterBootstrapTargets();
            catalog.RegisterNativeTargets();
            catalog.RegisterToolTargets();
            catalog.RegisterSocialTargets();
            catalog.RegisterDlcTargets();
            catalog.RegisterWorldTargets();
            catalog.RegisterInfrastructureTargets();
            catalog.ResolveAll();
            catalog.AbiManifest = U59GameAbiManifest.Create(
                new U59GameAbiManifestSource
                {
                    GameAssembly = typeof(Game).Assembly,
                    FirstPassAssembly = typeof(StateMachineUpdater).Assembly,
                    UnityCoreAssembly = typeof(UnityEngine.MonoBehaviour).Assembly,
                    Methods = catalog._resolved,
                    Inventories = catalog._inventories
                });
            catalog.RegisterNativeProducerTargetFacts();
            catalog.ValidateKInstantiateOverloadSet();
            return catalog;
        }

        public MethodInfo Get(string targetId)
        {
            if (!_resolved.TryGetValue(targetId, out MethodInfo method))
                throw new InvalidOperationException(
                    $"U59 Harmony target '{targetId}' has not been resolved.");
            return method;
        }

        public SyncMethodDescriptor Describe(
            string targetId,
            string proposalReturnAdapterId = "")
        {
            RequireIngressTarget(targetId);
            MethodInfo method = Get(targetId);
            ProposalReturnPolicy returnPolicy = method.ReturnType == typeof(void)
                ? ProposalReturnPolicy.Void
                : ProposalReturnPolicy.ExplicitAdapter;
            if (returnPolicy == ProposalReturnPolicy.Void
                && !string.IsNullOrEmpty(proposalReturnAdapterId))
                throw new ArgumentException(
                    "Void Harmony ingress cannot declare a return adapter.",
                    nameof(proposalReturnAdapterId));
            return new SyncMethodDescriptor(
                method.DeclaringType.FullName,
                method.Name,
                method.GetParameters().Select(
                    parameter => parameter.ParameterType.FullName),
                method.ReturnType.FullName,
                returnPolicy,
                proposalReturnAdapterId,
                Fingerprint(targetId));
        }

        public HarmonyIngressBinding Bind(
            string targetId,
            SyncMethodDescriptor descriptor,
            ProposalRegistryId proposalId,
            RegistryId executionRegistrationId)
            => Bind(targetId, descriptor, new[]
            {
                new HarmonyIngressRoute(proposalId, executionRegistrationId)
            });

        public HarmonyIngressBinding Bind(
            string targetId,
            SyncMethodDescriptor descriptor,
            IEnumerable<HarmonyIngressRoute> routes)
        {
            if (_frozen)
                throw new InvalidOperationException("U59 Harmony ingress bindings are frozen.");
            RegistrationValidationResult validation =
                new U59HarmonyIngressValidator(this).Validate(targetId, descriptor);
            if (!validation.IsValid)
                throw new InvalidOperationException(validation.FailureDetail);
            if (_bindings.ContainsKey(targetId))
                throw new InvalidOperationException(
                    $"U59 Harmony ingress '{targetId}' is already bound.");
            var binding = new HarmonyIngressBinding(
                targetId, descriptor, routes);
            _bindings.Add(targetId, binding);
            return binding;
        }

        public HarmonyIngressBinding BindHostNativeObservation(
            string targetId,
            SyncMethodDescriptor descriptor,
            RegistryId executionRegistrationId)
        {
            if (_frozen)
                throw new InvalidOperationException("U59 Harmony ingress bindings are frozen.");
            RegistrationValidationResult validation =
                new U59HarmonyIngressValidator(this).Validate(targetId, descriptor);
            if (!validation.IsValid)
                throw new InvalidOperationException(validation.FailureDetail);
            if (_bindings.ContainsKey(targetId))
                throw new InvalidOperationException(
                    $"U59 Harmony ingress '{targetId}' is already bound.");
            var binding = new HarmonyIngressBinding(
                targetId, descriptor, executionRegistrationId);
            _bindings.Add(targetId, binding);
            return binding;
        }

        public HarmonyIngressBinding GetBinding(string targetId)
        {
            if (!_bindings.TryGetValue(targetId, out HarmonyIngressBinding binding))
                throw new InvalidOperationException(
                    $"U59 Harmony ingress '{targetId}' has not been bound.");
            return binding;
        }

        public HarmonyExecutionPermitIssuer CreatePermitIssuer(
            NativeMutationGate mutationGate)
        {
            if (_frozen)
                throw new InvalidOperationException("U59 Harmony ingress catalog is already frozen.");
            if (_bindings.Count == 0)
                throw new InvalidOperationException(
                    "At least one exact U59 Harmony ingress must be bound.");
            _frozen = true;
            return new HarmonyExecutionPermitIssuer(_bindings.Values, mutationGate);
        }

        internal string Fingerprint(string targetId)
        {
            if (!_signatures.ContainsKey(targetId))
                throw new InvalidOperationException(
                    $"Unknown U59 Harmony target '{targetId}'.");
            return AbiManifest.GetTarget(targetId).Fingerprint;
        }

        private void RegisterBootstrapTargets()
        {
            Register("game.sim-every-tick", Signature<Game>(
                "SimEveryTick", typeof(void), false, typeof(float))
                .WithParameterNames("dt"));
            Register("game.on-spawn", Signature<Game>(
                nameof(Game.OnSpawn), typeof(void), false));
            Register("save.load-world-gen", Signature<SaveLoader>(
                nameof(SaveLoader.LoadFromWorldGen), typeof(bool), false));
            Register("save.load-reader", Signature<SaveLoader>(
                nameof(SaveLoader.Load), typeof(bool), false, typeof(IReader)));
            Register("lifecycle.on-spawn", Signature<KMonoBehaviour>(
                nameof(KMonoBehaviour.OnSpawn), typeof(void), false));
            Register("lifecycle.on-clean-up", Signature<KMonoBehaviour>(
                nameof(KMonoBehaviour.OnCleanUp), typeof(void), false));
        }

        private void Register(string targetId, NativeMethodSignature signature)
        {
            RegisterTarget(
                targetId, signature, U59AbiTargetInventory.ProtocolSurface);
            _ingressTargetIds.Add(targetId);
        }

        private void RegisterNative(string targetId, NativeMethodSignature signature)
            => RegisterTarget(
                targetId, signature, U59AbiTargetInventory.ProtocolSurface);

        private void RegisterInfrastructure(
            string targetId,
            NativeMethodSignature signature)
            => RegisterTarget(
                targetId, signature, U59AbiTargetInventory.RuntimeInfrastructure);

        private void RegisterTarget(
            string targetId,
            NativeMethodSignature signature,
            U59AbiTargetInventory inventory)
        {
            if (!_signatures.TryAdd(targetId, signature))
                throw new InvalidOperationException(
                    $"U59 target '{targetId}' is already registered.");
            _inventories.Add(targetId, inventory);
        }

        internal void RequireIngressTarget(string targetId)
        {
            if (!_ingressTargetIds.Contains(targetId))
                throw new InvalidOperationException(
                    $"U59 native target '{targetId}' is not a Harmony ingress.");
        }

        partial void RegisterToolTargets();
        partial void RegisterNativeTargets();
        partial void RegisterNativeProducerTargetFacts();
        partial void RegisterSocialTargets();
        partial void RegisterDlcTargets();
        partial void RegisterWorldTargets();
    }
}
