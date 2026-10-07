using System;
using ONI_Together.Diagnostics;
using UnityEngine;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    // Retain values only. Scene objects and UI selections belong to the old
    // world and must never survive a native reload through this cache.
    internal sealed class RecoveryViewPosition
    {
        private readonly Vector3 _position;
        private readonly float _size;
        private readonly int _world;

        private RecoveryViewPosition(Vector3 position, float size, int world)
        { _position = position; _size = size; _world = world; }

        internal static RecoveryViewPosition Capture()
        {
            CameraController controller = CameraController.Instance;
            if (controller?.baseCamera == null || ClusterManager.Instance == null) return null;
            return new RecoveryViewPosition(controller.baseCamera.transform.position,
                controller.OrthographicSize, ClusterManager.Instance.activeWorldId);
        }

        internal void Restore()
        {
            try
            {
                CameraController controller = CameraController.Instance;
                int cell = Grid.PosToCell(_position);
                if (controller == null || ClusterManager.Instance == null
                    || ClusterManager.Instance.activeWorldId != _world
                    || !Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != _world) return;
                controller.SetTargetPos(_position, _size, false);
            }
            catch (Exception error)
            {
                ProductionLog.LogWarning("[recovery] camera position could not be restored: " + error.Message);
            }
        }
    }
}
