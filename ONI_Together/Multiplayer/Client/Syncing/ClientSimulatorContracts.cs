using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Client.Syncing
{
    public interface IClientStateHashPortFactory
    {
        IClientStateHashPort Create(Client.Session.ClientEpochBinding binding);
    }

    public interface IClientStateHashPort
    {
        ClientStateHashResult Compute(
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long lastExecutedSequence);
    }

    public sealed class ClientStateHashResult
    {
        public ImmutableDigest StateHash { get; }
        public string FailureDetail { get; }
        public bool Succeeded => StateHash != null;

        private ClientStateHashResult(
            ImmutableDigest stateHash,
            string failureDetail)
        {
            StateHash = stateHash;
            FailureDetail = failureDetail ?? string.Empty;
        }

        public static ClientStateHashResult Success(ImmutableDigest stateHash)
            => new ClientStateHashResult(
                stateHash ?? throw new ArgumentNullException(nameof(stateHash)),
                string.Empty);

        public static ClientStateHashResult Failure(string detail)
            => new ClientStateHashResult(
                null,
                string.IsNullOrWhiteSpace(detail)
                    ? "State hash computation failed."
                    : detail);
    }

    public sealed class ClientSimulatorRuntime
    {
        public SimulationApplyCursor ApplyCursor { get; }
        public ClientPendingTickLedger PendingTicks { get; }
        public IClientStateHashPort StateHash { get; }
        public IZeroCommandTickRandomPort ZeroCommandRandom { get; }
        public IP13GenerationNativeStepPlanPort NativeStepPlans { get; }

        public ClientSimulatorRuntime(
            SimulationApplyCursor applyCursor,
            ClientPendingTickLedger pendingTicks,
            IClientStateHashPort stateHash,
            IZeroCommandTickRandomPort zeroCommandRandom,
            IP13GenerationNativeStepPlanPort nativeStepPlans)
        {
            ApplyCursor = applyCursor
                ?? throw new ArgumentNullException(nameof(applyCursor));
            PendingTicks = pendingTicks
                ?? throw new ArgumentNullException(nameof(pendingTicks));
            StateHash = stateHash
                ?? throw new ArgumentNullException(nameof(stateHash));
            ZeroCommandRandom = zeroCommandRandom
                ?? throw new ArgumentNullException(nameof(zeroCommandRandom));
            NativeStepPlans = nativeStepPlans
                ?? throw new ArgumentNullException(nameof(nativeStepPlans));
        }
    }
}
