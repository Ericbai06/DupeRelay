#if DEBUG
using System;
using System.Globalization;
using System.Text;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeSimEveryTickDebugProbe
    {
        private const string Marker = "[DEBUG-SIM-EVERY-TICK]";
        private const int MaximumEmissions = 256;
        private static readonly object Gate = new object();
        private static string _lastFingerprint;
        private static int _emissionCount;
        private static int _boundaryEmissionCount;
        private static long _invocationOrdinal;

        internal static Snapshot Capture(
            NativePreGenerationNativeTickFactsSource preGenerationTicks,
            NativeCanonicalSimulationStatePort nativeState)
        {
            if (preGenerationTicks == null)
                throw new ArgumentNullException(nameof(preGenerationTicks));
            if (nativeState == null)
                throw new ArgumentNullException(nameof(nativeState));
            return new Snapshot(
                CaptureRuntimeStatus(),
                CaptureGamePresence(),
                preGenerationTicks.State.ToString(),
                nativeState.CaptureDebugLayoutState());
        }

        internal static void Record(
            float beforeDeltaTime,
            float afterDeltaTime,
            SimulationTickStart start,
            Snapshot before,
            Snapshot after)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            if (before == null) throw new ArgumentNullException(nameof(before));
            if (after == null) throw new ArgumentNullException(nameof(after));
            try
            {
                string decision = start.GetType().FullName;
                string beforeDelta = Format(beforeDeltaTime);
                string afterDelta = Format(afterDeltaTime);
                string fingerprint = string.Concat(
                    decision, "|", beforeDelta, "|", afterDelta, "|",
                    before.ToFingerprint(), "|", after.ToFingerprint());
                long ordinal;
                lock (Gate)
                {
                    ordinal = ++_invocationOrdinal;
                    if (_emissionCount >= MaximumEmissions
                        || string.Equals(
                            _lastFingerprint,
                            fingerprint,
                            StringComparison.Ordinal))
                    {
                        return;
                    }
                    _lastFingerprint = fingerprint;
                    _emissionCount++;
                    Debug.Log(BuildMessage(
                        ordinal,
                        decision,
                        beforeDelta,
                        afterDelta,
                        before,
                        after));
                }
            }
            catch (Exception error)
            {
                Debug.Log(string.Concat(
                    Marker,
                    "diagnostic_error=",
                    error.GetType().FullName));
            }
        }

        internal static void RecordBoundary(string boundary, string detail)
        {
            if (string.IsNullOrWhiteSpace(boundary))
                throw new ArgumentException(nameof(boundary));
            try
            {
                lock (Gate)
                {
                    if (_boundaryEmissionCount >= 64)
                        return;
                    _boundaryEmissionCount++;
                    Debug.Log(string.Concat(
                        Marker,
                        "boundary=",
                        boundary,
                        ",detail=",
                        detail ?? "none"));
                }
            }
            catch (Exception error)
            {
                Debug.Log(string.Concat(
                    Marker,
                    "boundary_diagnostic_error=",
                    error.GetType().FullName));
            }
        }

        private static string BuildMessage(
            long ordinal,
            string decision,
            string beforeDelta,
            string afterDelta,
            Snapshot before,
            Snapshot after)
        {
            var message = new StringBuilder(Marker);
            message.Append("ordinal=").Append(ordinal.ToString(
                CultureInfo.InvariantCulture));
            message.Append("decision=").Append(decision);
            message.Append("dt_before=").Append(beforeDelta);
            message.Append("dt_after=").Append(afterDelta);
            message.Append("before=").Append(before.ToLogFields());
            message.Append("after=").Append(after.ToLogFields());
            return message.ToString();
        }

        private static string CaptureGamePresence()
        {
            try
            {
                return Game.Instance == null ? "absent" : "present";
            }
            catch (Exception error)
            {
                return "read-error:" + error.GetType().Name;
            }
        }

        private static string CaptureRuntimeStatus()
        {
            try
            {
                if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                        out RuntimeSessionStatus status))
                {
                    return "not-installed";
                }
                string role = status.Role.HasValue
                    ? status.Role.Value.ToString()
                    : "none";
                string generation = status.WorldLoad.CanonicalGeneration.HasValue
                    ? status.WorldLoad.CanonicalGeneration.Value.ToString(
                        CultureInfo.InvariantCulture)
                    : "none";
                string clientEpoch = status.ClientEpoch.HasValue
                    ? status.ClientEpoch.Value.ToString()
                    : "none";
                return string.Concat(
                    "role=", role,
                    ",world=", status.WorldLoad.Phase,
                    ",generation=", generation,
                    ",live=", status.IsLive,
                    ",client_bound=", status.IsClientBound,
                    ",client_epoch=", clientEpoch,
                    ",client_terminal=", status.IsClientTerminal);
            }
            catch (Exception error)
            {
                return "read-error:" + error.GetType().Name;
            }
        }

        private static string Format(float value)
            => value.ToString("R", CultureInfo.InvariantCulture);

        internal sealed class Snapshot
        {
            private readonly string _runtimeStatus;
            private readonly string _gamePresence;
            private readonly string _preGenerationState;
            private readonly string _nativeLayoutState;

            internal Snapshot(
                string runtimeStatus,
                string gamePresence,
                string preGenerationState,
                string nativeLayoutState)
            {
                _runtimeStatus = runtimeStatus;
                _gamePresence = gamePresence;
                _preGenerationState = preGenerationState;
                _nativeLayoutState = nativeLayoutState;
            }

            internal string ToFingerprint()
                => string.Concat(
                    _runtimeStatus, "|", _gamePresence, "|",
                    _preGenerationState, "|", _nativeLayoutState);

            internal string ToLogFields()
                => string.Concat(
                    "runtime=", _runtimeStatus,
                    ",game=", _gamePresence,
                    ",pre_generation=", _preGenerationState,
                    ",native_layout=", _nativeLayoutState);
        }
    }
}
#endif
