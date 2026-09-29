using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeWorldSpeedProposalIngress
    {
        private static readonly WorldProposalCodec<GameplaySpeedProposal> Codec = new();
        private static long _nextCausalSequence;

        internal static bool TogglePausePrefix(SpeedControlScreen __instance)
        {
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(
                    out var bindings, out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(
                bindings.Require("world.speed.toggle-pause"),
                () => Capture(__instance)) == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(SpeedControlScreen screen)
        {
            if (screen == null)
                throw new InvalidOperationException("Native speed control is unavailable.");
            GameplaySpeed speed = screen.IsPaused
                ? (GameplaySpeed)screen.GetSpeed()
                : GameplaySpeed.Paused;
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException("World speed causal sequence overflowed.");
            return new NativeProposal(
                WorldContractIds.GameplaySpeedProposal,
                WorldContractIds.GameplaySpeedProposal.Value + ":"
                    + sequence.ToString(CultureInfo.InvariantCulture),
                Codec.Encode(new GameplaySpeedProposal(speed)));
        }
    }
}
