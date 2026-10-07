using System;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeWorldSpeedProposalIngress
    {
        private static readonly WorldProposalCodec<GameplaySpeedProposal> Codec = new();
        [ThreadStatic] private static int _nativeHoldTransitionDepth;

        // Pause/Unpause own local UI holds. Unpause also refreshes SetSpeed
        // synchronously; that refresh belongs to its caller and is not a new
        // player intent. Bracket those native calls without patching their holds.
        internal static void NativeHoldTransitionPrefix() => _nativeHoldTransitionDepth++;
        internal static Exception NativeHoldTransitionFinalizer(Exception __exception)
        {
            _nativeHoldTransitionDepth--;
            return __exception;
        }

        internal static bool SetSpeedPrefix(int __0)
        {
            if (_nativeHoldTransitionDepth != 0)
                return true;
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(
                    out var bindings, out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(bindings.Require("world.speed.set"),
                () => Capture(new GameplaySpeedProposal((GameplaySpeed)(__0 % 3), true)))
                    == HarmonyCallDisposition.RunOriginal;
        }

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
            GameplaySpeed speed = Simulation.CanonicalGameplayPause.IsPaused
                ? (GameplaySpeed)screen.GetSpeed()
                : GameplaySpeed.Paused;
            return Capture(new GameplaySpeedProposal(speed));
        }

        private static NativeProposal Capture(GameplaySpeedProposal proposal)
        {
            return new NativeProposal(
                WorldContractIds.GameplaySpeedProposal,
                NativeProposalCausalKeys.Next(WorldContractIds.GameplaySpeedProposal),
                Codec.Encode(proposal));
        }
    }
}
