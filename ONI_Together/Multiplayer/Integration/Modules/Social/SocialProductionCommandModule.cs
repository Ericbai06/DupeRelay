using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.U59;
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;
using ONI_Together.Multiplayer.GameBridge.U59.Social;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Modules.Social
{
    public sealed class SocialU59ProductionDependencies
    {
        public LifecycleRegistry Lifecycles { get; }
        public U59NativeTargetHandlePort NativeTargets { get; }
        public NativeMutationGate MutationGate { get; }
        public IPolicyRevisionPlanningPort Revisions { get; }
        public IHarmonyExecutionPermitIssuer PermitIssuer { get; }
        public SocialHarmonyIngressBindings IngressBindings { get; }

        public SocialU59ProductionDependencies(
            LifecycleRegistry lifecycles,
            U59NativeTargetHandlePort nativeTargets,
            NativeMutationGate mutationGate,
            IPolicyRevisionPlanningPort revisions,
            IHarmonyExecutionPermitIssuer permitIssuer,
            SocialHarmonyIngressBindings ingressBindings)
        {
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            NativeTargets = nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets));
            MutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
            Revisions = revisions ?? throw new ArgumentNullException(nameof(revisions));
            PermitIssuer = permitIssuer ?? throw new ArgumentNullException(nameof(permitIssuer));
            IngressBindings = ingressBindings
                ?? throw new ArgumentNullException(nameof(ingressBindings));
        }
    }

    public sealed class SocialProductionCommandModule : IProductionCommandModule
    {
        private readonly SocialProposalCatalog _proposals = new();
        private readonly SocialExecutionCatalog _social;
        private readonly PolicyExecutionCatalog _policy;
        private readonly SchedulePlannerCatalog _schedulePlanners;
        private readonly PolicyPlannerCatalog _policyPlanners;

        public string ModuleId => "social.production";

        public SocialProductionCommandModule(
            SocialExecutionCatalog social,
            PolicyExecutionCatalog policy,
            IPolicyRevisionPlanningPort revisions)
        {
            _social = social ?? throw new ArgumentNullException(nameof(social));
            _policy = policy ?? throw new ArgumentNullException(nameof(policy));
            _schedulePlanners = new SchedulePlannerCatalog(
                revisions ?? throw new ArgumentNullException(nameof(revisions)));
            _policyPlanners = new PolicyPlannerCatalog(revisions);
        }

        public static SocialHarmonyIngressBindings BindU59Ingress(
            U59HarmonyTargetCatalog catalog)
            => SocialHarmonyIngressCatalog.Bind(
                catalog ?? throw new ArgumentNullException(nameof(catalog)));

        public static SocialProductionCommandModule CreateU59(
            SocialU59ProductionDependencies dependencies)
        {
            if (dependencies == null) throw new ArgumentNullException(nameof(dependencies));
            var targets = new U59SocialTargetPort(
                dependencies.Lifecycles, dependencies.NativeTargets);
            var schedules = new U59ScheduleNativePort(
                dependencies.NativeTargets,
                dependencies.PermitIssuer,
                dependencies.IngressBindings);
            var policies = new U59PolicyNativePorts(
                dependencies.NativeTargets,
                dependencies.PermitIssuer,
                dependencies.IngressBindings);
            return new SocialProductionCommandModule(
                new SocialExecutionCatalog(schedules, targets, dependencies.MutationGate),
                new PolicyExecutionCatalog(
                    targets, policies, policies, policies, dependencies.MutationGate),
                dependencies.Revisions);
        }

        public void RegisterProposals(ProposalRegistryBuilder builder)
            => _proposals.Register(builder);
        public void RegisterExecutions(SyncRegistryBuilder builder)
        {
            _social.Register(builder);
            _policy.Register(builder);
        }
        public void RegisterPlanners(HostCommandPlannerRegistryBuilder builder)
        {
            _schedulePlanners.Register(builder);
            _policyPlanners.Register(builder);
        }
    }
}
