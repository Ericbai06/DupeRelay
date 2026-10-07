using System;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Harmony
{
    public enum HarmonyCallDisposition
    {
        SkipOriginal = 1,
        RunOriginal = 2
    }

    public sealed class NativeProposal
    {
        public ProposalRegistryId ProposalId { get; }
        public string CausalKey { get; }
        public ImmutablePayload Payload { get; }

        public NativeProposal(
            ProposalRegistryId proposalId,
            string causalKey,
            ImmutablePayload payload)
        {
            ProposalId = proposalId
                ?? throw new ArgumentNullException(nameof(proposalId));
            if (string.IsNullOrWhiteSpace(causalKey))
                throw new ArgumentException("Causal key is required.", nameof(causalKey));
            CausalKey = causalKey;
            Payload = payload == null
                ? throw new ArgumentNullException(nameof(payload))
                : new ImmutablePayload(payload.ToArray());
        }
    }

    public interface INativeProposalSink
    {
        void Submit(IProposalRegistration registration, NativeProposal proposal);
    }

    public sealed class HarmonySyncBridge
    {
        private readonly ProposalRegistry _registry;
        private readonly SyncPatchRegistry _patchRegistry;
        private readonly HarmonyExecutionPermitIssuer _permitIssuer;
        private readonly INativeProposalSink _proposalSink;
        private readonly IProductionNativeProposalIngressPolicy
            _proposalIngressPolicy;

        public HarmonySyncBridge(
            ProposalRegistry registry,
            SyncPatchRegistry patchRegistry,
            HarmonyExecutionPermitIssuer permitIssuer,
            INativeProposalSink proposalSink,
            IProductionNativeProposalIngressPolicy proposalIngressPolicy)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _patchRegistry = patchRegistry
                ?? throw new ArgumentNullException(nameof(patchRegistry));
            _permitIssuer = permitIssuer
                ?? throw new ArgumentNullException(nameof(permitIssuer));
            _proposalSink = proposalSink ?? throw new ArgumentNullException(nameof(proposalSink));
            _proposalIngressPolicy = proposalIngressPolicy
                ?? throw new ArgumentNullException(nameof(proposalIngressPolicy));
        }

        internal bool HasExecutionPermitForIngress(string targetId)
            => _permitIssuer.HasExecutionPermitForIngress(targetId);

        internal bool IsExecutingRegistration(RegistryId registrationId)
            => _permitIssuer.CurrentContext is ExecutionMutationContext execution
                && execution.CommandContext.Command.RegistryId.Equals(registrationId);

        public HarmonyCallDisposition Enter(
            HarmonyIngressBinding ingress,
            Func<NativeProposal> capture)
            => EnterCore(ingress, capture, false);

        internal HarmonyCallDisposition EnterStrict(HarmonyIngressBinding ingress, Func<NativeProposal> capture)
            => EnterCore(ingress, capture, true);

        private HarmonyCallDisposition EnterCore(HarmonyIngressBinding ingress, Func<NativeProposal> capture, bool strict)
        {
            if (ingress == null)
                throw new ArgumentNullException(nameof(ingress));
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            RequireMode(ingress, HarmonyIngressMode.ClientProposal);
            return _proposalIngressPolicy.Resolve() switch
            {
                ProductionNativeProposalIngressDisposition
                        .CommandExecutionRunOriginal =>
                    AuthorizeExecution(ingress),
                ProductionNativeProposalIngressDisposition
                        .NoInstalledSessionRunOriginal =>
                    HarmonyCallDisposition.RunOriginal,
                ProductionNativeProposalIngressDisposition
                        .ActiveSubmitAndSkip =>
                    SubmitProposal(ingress, capture, strict),
                ProductionNativeProposalIngressDisposition.SkipOriginal =>
                    HarmonyCallDisposition.SkipOriginal,
                _ => throw new InvalidOperationException(
                    "Unknown native proposal ingress disposition.")
            };
        }

        private HarmonyCallDisposition AuthorizeExecution(
            HarmonyIngressBinding ingress)
        {
            if (_permitIssuer.CurrentContext is not ExecutionMutationContext execution)
                throw new InvalidOperationException(
                    "Native proposal ingress policy declared command execution without an execution context.");
            _permitIssuer.AuthorizeExecution(ingress, execution.CommandContext);
            return HarmonyCallDisposition.RunOriginal;
        }

        private HarmonyCallDisposition SubmitProposal(
            HarmonyIngressBinding ingress,
            Func<NativeProposal> capture, bool strict)
        {
            if (_permitIssuer.CurrentContext != null)
                return HarmonyCallDisposition.SkipOriginal;
            NativeProposal proposal;
            try
            {
                proposal = capture()
                    ?? throw new InvalidOperationException(
                        "Harmony proposal capture returned null.");
            }
            catch (Exception failure)
            {
                if (strict) throw;
                // Capture reads live tool and world state, so it can fail on
                // an edge the player can reach. Same containment as the submit
                // below: report and drop, never unwind into the game's tool.
                Diagnostics.ProductionLog.WarnEverySeconds(
                    "harmony-ingress.capture." + ingress.TargetId,
                    5.0,
                    () => "[harmony-ingress] " + ingress.TargetId
                        + " could not capture its proposal: " + failure.Message);
                return HarmonyCallDisposition.SkipOriginal;
            }
            if (!ingress.TryGetRoute(
                    proposal.ProposalId,
                    out HarmonyIngressRoute route))
                throw new InvalidOperationException(
                    "Harmony proposal id is not declared by the exact ingress binding.");
            RequireClientProposalPatchRegistration(ingress, route);
            if (!_registry.TryGet(proposal.ProposalId, out IProposalRegistration registration))
                throw new InvalidOperationException(
                    $"Native proposal references unknown registration '{proposal.ProposalId}'.");
            if (!registration.AllowedOutputRegistrations.Contains(
                    route.ExecutionRegistrationId))
                throw new InvalidOperationException(
                    "Harmony ingress execution route is not allowed by its proposal registration.");
            // Contained, and skipping either way. This runs inside a Harmony
            // prefix on a vanilla tool method, so an escaping exception is not
            // a failed action -- it unwinds through ONI's own tool code and
            // drops the player on the mod-crash screen, which is what a single
            // rejected dig order did. Skipping keeps the peers identical: the
            // action reached no simulation, here or anywhere else.
            try
            {
                _proposalSink.Submit(registration, proposal);
            }
            catch (Exception failure)
            {
                if (strict) throw;
                // Throttled, and a warning rather than an error: one drag is
                // one proposal per cell, and a per-cell Debug.LogError puts ONI
                // on its "a mod caused an error" screen even though nothing
                // escaped this method.
                Diagnostics.ProductionLog.WarnEverySeconds(
                    "harmony-ingress.submit." + ingress.TargetId,
                    5.0,
                    () => "[harmony-ingress] " + ingress.TargetId
                        + " dropped a proposal: " + failure.Message);
            }
            return HarmonyCallDisposition.SkipOriginal;
        }

        private void RequireClientProposalPatchRegistration(
            HarmonyIngressBinding ingress,
            HarmonyIngressRoute route)
        {
            SyncMethodRegistration method = RequireMethodPatchRegistration(ingress);
            if (method.Mode is not SyncMethodRegistrationMode.ClientProposal clientProposal
                || clientProposal.Routes.Count(candidate =>
                    candidate.ProposalRegistryId.Equals(route.ProposalId)
                    && candidate.ExecutionRegistrationId.Equals(
                        route.ExecutionRegistrationId)) != 1)
            {
                throw new InvalidOperationException(
                    "Harmony proposal ingress does not match its frozen patch registration.");
            }
        }

        private void RequireHostNativeObservationPatchRegistration(
            HarmonyIngressBinding ingress)
        {
            SyncMethodRegistration method = RequireMethodPatchRegistration(ingress);
            if (method.Mode is not SyncMethodRegistrationMode.HostNativeObservation
                    hostNativeObservation
                || !hostNativeObservation.ExecutionRegistrationId.Equals(
                    ingress.ObservationExecutionRegistrationId))
            {
                throw new InvalidOperationException(
                    "Harmony host-native observation ingress does not match its frozen patch registration.");
            }
        }

        private SyncMethodRegistration RequireMethodPatchRegistration(
            HarmonyIngressBinding ingress)
        {
            if (!_patchRegistry.TryGet(
                    ingress.Descriptor.BindingKey,
                    out ISyncPatchRegistration patch)
                || patch is not SyncMethodRegistration method
                || !string.Equals(
                    method.Descriptor.BindingKey,
                    ingress.Descriptor.BindingKey,
                    StringComparison.Ordinal)
                || !string.Equals(
                    method.Descriptor.BindingFingerprint,
                    ingress.Descriptor.BindingFingerprint,
                    StringComparison.Ordinal)
                || !method.Descriptor.ContractFingerprint.Equals(
                    ingress.Descriptor.ContractFingerprint))
            {
                throw new InvalidOperationException(
                    "Harmony ingress does not match its frozen patch registration.");
            }
            return method;
        }

        public HarmonyCallDisposition EnterHostNativeObservation(
            HarmonyIngressBinding ingress,
            Func<bool> admit)
        {
            if (ingress == null)
                throw new ArgumentNullException(nameof(ingress));
            if (admit == null)
                throw new ArgumentNullException(nameof(admit));
            RequireMode(ingress, HarmonyIngressMode.HostNativeObservation);
            RequireHostNativeObservationPatchRegistration(ingress);
            if (_permitIssuer.CurrentContext is ExecutionMutationContext execution)
            {
                _permitIssuer.AuthorizeExecution(ingress, execution.CommandContext);
                return HarmonyCallDisposition.RunOriginal;
            }
            if (_permitIssuer.CurrentContext != null)
                throw new InvalidOperationException(
                    "Host-native Harmony observation cannot run from '"
                    + _permitIssuer.CurrentContext.Kind + "' context.");
            if (!admit())
                throw new InvalidOperationException(
                    "Host-native Harmony observation admission was rejected.");
            return HarmonyCallDisposition.SkipOriginal;
        }

        private static void RequireMode(
            HarmonyIngressBinding ingress,
            HarmonyIngressMode expected)
        {
            if (ingress.Mode != expected)
                throw new InvalidOperationException(
                    $"Harmony ingress '{ingress.TargetId}' is '{ingress.Mode}', not '{expected}'.");
        }

    }
}
