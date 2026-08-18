using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public interface IRuntimeStatusPort
    {
        RuntimeSessionStatus Read();
    }

    public sealed class WorldLoadDispatchStatus
    {
        public WorldLoadDispatchPhase Phase { get; }
        public long? CanonicalGeneration { get; }

        internal WorldLoadDispatchStatus(
            WorldLoadDispatchPhase phase,
            long canonicalGeneration)
        {
            if (!Enum.IsDefined(typeof(WorldLoadDispatchPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            if (canonicalGeneration < 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if ((phase == WorldLoadDispatchPhase.Quarantined
                    && canonicalGeneration != 0)
                || (phase is WorldLoadDispatchPhase.Loading
                        or WorldLoadDispatchPhase.Live
                    && canonicalGeneration == 0))
            {
                throw new ArgumentException(
                    "Only a quarantined dispatch gate can be generation-unbound.");
            }
            Phase = phase;
            CanonicalGeneration = canonicalGeneration == 0
                ? null
                : canonicalGeneration;
        }
    }

    public sealed class RuntimeSessionStatus
    {
        public MultiplayerRuntimeRole? Role { get; }
        public bool IsRoleBound => Role.HasValue;
        public WorldLoadDispatchStatus WorldLoad { get; }
        public bool IsLive => IsRoleBound
            && WorldLoad.Phase == WorldLoadDispatchPhase.Live;
        public bool IsClientBound { get; }
        public ClientEpochState? ClientEpoch { get; }
        public long? ClientCanonicalGeneration { get; }
        public long? ClientConnectionGeneration { get; }
        public bool IsClientTerminal { get; }
        public TransportFaultCause? ClientTransportFaultCause { get; }
        public string ClientTransportFaultDetail { get; }
        public string ClientTransportState { get; }
        public int? ClientTransportEndReason { get; }
        public string ClientTransportEndDebug { get; }
        public string ClientTransportConnectionDescription { get; }
        public NativeMutationContextKind? NativeMutationContext { get; }
        public IReadOnlyList<RuntimeSessionPlayerStatus> Players { get; }

        internal RuntimeSessionStatus(
            MultiplayerRuntimeRole? role,
            WorldLoadDispatchStatus worldLoad,
            ClientRuntimeStatus client,
            TransportPumpOutcome transportFault,
            NativeMutationContextKind? nativeMutationContext,
            IReadOnlyList<RuntimeSessionPlayerStatus> players)
        {
            if (role.HasValue
                && !Enum.IsDefined(typeof(MultiplayerRuntimeRole), role.Value))
                throw new ArgumentOutOfRangeException(nameof(role));
            WorldLoad = worldLoad
                ?? throw new ArgumentNullException(nameof(worldLoad));
            if (client == null)
                throw new ArgumentNullException(nameof(client));
            if ((role == MultiplayerRuntimeRole.Client) != client.IsBound)
                throw new ArgumentException(
                    "Client runtime binding must match the root session role.",
                    nameof(client));
            if (client.IsBound
                && worldLoad.CanonicalGeneration.HasValue
                && client.CanonicalGeneration.HasValue
                && worldLoad.CanonicalGeneration.Value
                    != client.CanonicalGeneration.Value.Value)
            {
                throw new ArgumentException(
                    "Client runtime and world-load generations must match.",
                    nameof(client));
            }
            Role = role;
            IsClientBound = client.IsBound;
            ClientEpoch = client.IsBound ? client.EpochState : null;
            ClientCanonicalGeneration = client.IsBound
                ? client.CanonicalGeneration.Value.Value
                : null;
            ClientConnectionGeneration = client.ConnectionGeneration.HasValue
                ? client.ConnectionGeneration.Value.Value
                : null;
            TransportFaultCause? clientTransportFaultCause =
                transportFault?.FaultCause;
            IsClientTerminal = client.IsTerminal || clientTransportFaultCause.HasValue;
            ClientTransportFaultCause = clientTransportFaultCause;
            ClientTransportFaultDetail = transportFault?.Inner?.Message;
            NativeTransportFaultDetails nativeFault = transportFault?.NativeFault;
            ClientTransportState = nativeFault?.ConnectionState;
            ClientTransportEndReason = nativeFault?.EndReason;
            ClientTransportEndDebug = nativeFault?.EndDebug;
            ClientTransportConnectionDescription =
                nativeFault?.ConnectionDescription;
            NativeMutationContext = nativeMutationContext;
            if (players == null) throw new ArgumentNullException(nameof(players));
            Players = Array.AsReadOnly(
                new List<RuntimeSessionPlayerStatus>(players).ToArray());
        }
    }

    public sealed class RuntimeSessionPlayerStatus
    {
        public string DisplayName { get; }
        public int? LatencyMs { get; }
        public bool IsLocal { get; }
        public bool IsHost { get; }
        public string ConnectionState { get; }

        internal RuntimeSessionPlayerStatus(
            string displayName,
            int? latencyMs,
            bool isLocal,
            bool isHost,
            string connectionState)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException(
                    "A runtime player requires a display name.",
                    nameof(displayName));
            if (latencyMs < 0)
                throw new ArgumentOutOfRangeException(nameof(latencyMs));
            DisplayName = displayName.Trim();
            LatencyMs = latencyMs;
            IsLocal = isLocal;
            IsHost = isHost;
            ConnectionState = string.IsNullOrWhiteSpace(connectionState)
                ? "Connecting"
                : connectionState.Trim();
        }
    }
}
