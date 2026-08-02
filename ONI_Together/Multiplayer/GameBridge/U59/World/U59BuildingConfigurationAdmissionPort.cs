using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.U59.World
{
    public sealed class U59BuildingConfigurationAdmissionPort
        : IBuildingConfigurationAdmissionPort
    {
        private readonly IWorldStateTargetPort _targets;
        private readonly U59NativeTargetHandlePort _nativeTargets;

        public U59BuildingConfigurationAdmissionPort(
            IWorldStateTargetPort targets,
            U59NativeTargetHandlePort nativeTargets)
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
                    "U59 building configuration target is not authoritative: " + failure);
            GameObject target = _nativeTargets.Require(resolved);
            U59BuildingConfigurationHandlers.RequireSupportedExactTarget(target, proposal);
        }
    }
}
