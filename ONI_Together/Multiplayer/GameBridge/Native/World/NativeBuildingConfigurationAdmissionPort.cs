using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    public sealed class NativeBuildingConfigurationAdmissionPort
        : IBuildingConfigurationAdmissionPort
    {
        private readonly IWorldStateTargetPort _targets;
        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeBuildingConfigurationAdmissionPort(
            IWorldStateTargetPort targets,
            NativeTargetHandlePort nativeTargets)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _nativeTargets = nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public void RequireSupported(BuildingConfigurationProposal proposal)
        {
            if (proposal == null) throw new ArgumentNullException(nameof(proposal));
            if (!_targets.TryResolve(proposal.Target, out ResolvedEntityTarget resolved,
                out TargetResolutionFailure failure))
                throw new InvalidOperationException(
                    "Native building configuration target is not authoritative: " + failure);
            GameObject target = _nativeTargets.Require(resolved);
            NativeBuildingConfigurationHandlers.RequireSupportedExactTarget(target, proposal);
        }
    }
}
