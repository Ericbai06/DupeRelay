using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Tools;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59MovePlanningReadAdapter : IMovePlanningReadPort
    {
        private readonly U59NativeTargetHandlePort _targets;

        public U59MovePlanningReadAdapter(U59NativeTargetHandlePort targets)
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
                "U59 move target has neither an active move monitor nor Movable.");
        }
    }
}
