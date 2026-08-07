using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Tools;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeMovePlanningReadAdapter : IMovePlanningReadPort
    {
        private readonly NativeTargetHandlePort _targets;

        public NativeMovePlanningReadAdapter(NativeTargetHandlePort targets)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
        }

        public MovePlanningResult Plan(SyncTargetId target)
        {
            GameObject gameObject = _targets.Require(target);
            MoveToLocationMonitor.Instance monitor = gameObject
                .GetComponent<Navigator>()
                ?.GetSMI<MoveToLocationMonitor.Instance>();
            if (monitor != null)
                return new MovePlanningResult(MoveNativeRoute.Monitor);
            if (gameObject.GetComponent<Movable>() != null)
                return new MovePlanningResult(MoveNativeRoute.Movable);
            throw new InvalidOperationException(
                "Native move target has neither an active move monitor nor Movable.");
        }
    }
}
