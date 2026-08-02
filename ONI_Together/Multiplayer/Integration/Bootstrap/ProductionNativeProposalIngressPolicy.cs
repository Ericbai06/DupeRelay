using System;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    internal sealed class ProductionNativeProposalIngressPolicy
        : IProductionNativeProposalIngressPolicy
    {
        private readonly object _gate = new object();
        private readonly NativeMutationGate _mutations;
        private RuntimeRoleSlot _roles;
        private IRuntimeStatusPort _runtime;
        private bool _installed;

        internal ProductionNativeProposalIngressPolicy(
            NativeMutationGate mutations)
        {
            _mutations = mutations
                ?? throw new ArgumentNullException(nameof(mutations));
        }

        internal void Bind(
            IRuntimeStatusPort runtime,
            RuntimeRoleSlot roles)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (roles == null) throw new ArgumentNullException(nameof(roles));
            lock (_gate)
            {
                if (_runtime != null || _roles != null)
                    throw new InvalidOperationException(
                        "Native proposal ingress policy is already bound.");
                _runtime = runtime;
                _roles = roles;
            }
        }

        internal void MarkInstalled()
        {
            lock (_gate)
            {
                if (_runtime == null || _roles == null)
                    throw new InvalidOperationException(
                        "Native proposal ingress policy has no root status and role sources.");
                _installed = true;
            }
        }

        internal void MarkUninstalled()
        {
            lock (_gate)
                _installed = false;
        }

        public ProductionNativeProposalIngressDisposition Resolve()
        {
            if (_mutations.Current?.Kind
                == NativeMutationContextKind.CommandExecution)
            {
                return ProductionNativeProposalIngressDisposition
                    .CommandExecutionRunOriginal;
            }
            IRuntimeStatusPort runtime = TryGetInstalledRuntime();
            if (runtime == null)
            {
                return ProductionNativeProposalIngressDisposition
                    .NoInstalledSessionRunOriginal;
            }
            RuntimeSessionStatus status = runtime.Read();
            RuntimeRoleSlot roles = RequireRoles();
            bool hasRole = roles.TryGet(out MultiplayerRuntimeRole role);
            if (!hasRole)
            {
                return !status.IsRoleBound
                    && status.WorldLoad.Phase == WorldLoadDispatchPhase.Quarantined
                    && !status.IsClientTerminal
                    ? ProductionNativeProposalIngressDisposition
                        .NoInstalledSessionRunOriginal
                    : ProductionNativeProposalIngressDisposition.SkipOriginal;
            }
            return status.IsRoleBound
                && status.Role == role
                && status.IsLive
                ? ProductionNativeProposalIngressDisposition.ActiveP13SubmitAndSkip
                : ProductionNativeProposalIngressDisposition.SkipOriginal;
        }

        private IRuntimeStatusPort TryGetInstalledRuntime()
        {
            lock (_gate)
                return _installed ? _runtime : null;
        }

        private RuntimeRoleSlot RequireRoles()
        {
            lock (_gate)
            {
                return _roles ?? throw new InvalidOperationException(
                    "Native proposal ingress policy has no runtime role source.");
            }
        }
    }
}
