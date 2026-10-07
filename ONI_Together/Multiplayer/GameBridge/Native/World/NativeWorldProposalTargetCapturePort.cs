using System;
using ONI_Together.Multiplayer.Common.Protocol;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    public sealed class NativeWorldProposalTargetCapturePort
    {
        private readonly NativeTargetHandlePort _targets;

        public NativeWorldProposalTargetCapturePort(NativeTargetHandlePort targets)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
        }

        public bool TryCapture(
            GameObject gameObject,
            CommandScope scope,
            out SyncTargetId target)
            => _targets.TryCapture(gameObject, scope, out target);

        public bool TryCapture(
            long netId,
            CommandScope scope,
            out SyncTargetId target)
            => _targets.TryCapture(netId, scope, out target);

#if DEBUG
        internal string DescribeCaptureForDiagnostics(GameObject gameObject)
            => _targets.DescribeCaptureForDiagnostics(gameObject);
#endif
    }

    public static class NativeWorldProposalTargetCapture
    {
        private static NativeWorldProposalTargetCapturePort _installed;

        public static void Install(NativeWorldProposalTargetCapturePort port)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            if (_installed != null)
                throw new InvalidOperationException(
                    "Native World proposal target capture is already installed.");
            _installed = port;
        }

        internal static void Uninstall(NativeWorldProposalTargetCapturePort port)
        {
            if (!ReferenceEquals(_installed, port))
                throw new InvalidOperationException(
                    "Native World proposal target capture does not match the installed runtime.");
            _installed = null;
        }

        internal static bool IsInstalled => _installed != null;

#if DEBUG
        internal static string DescribeCaptureForDiagnostics(GameObject gameObject)
            => _installed == null ? "captureInstalled=false;binding=unavailable"
                : "captureInstalled=true;" + _installed.DescribeCaptureForDiagnostics(gameObject);
#endif

        public static bool TryCapture(
            GameObject gameObject,
            CommandScope scope,
            out SyncTargetId target)
        {
            if (_installed == null)
                throw new InvalidOperationException(
                    "Native World proposal target capture was not installed.");
            return _installed.TryCapture(gameObject, scope, out target);
        }

        public static bool TryCapture(
            long netId,
            CommandScope scope,
            out SyncTargetId target)
        {
            if (_installed == null)
                throw new InvalidOperationException(
                    "Native World proposal target capture was not installed.");
            return _installed.TryCapture(netId, scope, out target);
        }
    }
}
