using System;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeWorldResearchProposalIngress
    {
        private static readonly WorldProposalCodec<ResearchProposal> Codec = new();
        [ThreadStatic] private static int _nativeResearchEffectDepth;

        internal static void NativeResearchEffectPrefix() => _nativeResearchEffectDepth++;
        internal static Exception NativeResearchEffectFinalizer(Exception __exception)
        {
            _nativeResearchEffectDepth--;
            return __exception;
        }

        internal static bool ResearchClickPrefix(ResearchEntry __instance)
        {
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(
                    out var bindings, out HarmonySyncBridge bridge))
                return true;
            // OnResearchClicked clears the old queue before SetActiveResearch;
            // capture at the UI entry so neither mutation runs speculatively.
            return bridge.Enter(bindings.Require("world.research.click"),
                () => Capture(__instance.targetTech, true)) == HarmonyCallDisposition.RunOriginal;
        }

        internal static bool SetActiveResearchPrefix(Tech __0, bool __1)
        {
            if (_nativeResearchEffectDepth != 0)
                return true;
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(
                    out var bindings, out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(bindings.Require("world.research.set-active"),
                () => Capture(__0, __1)) == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(Tech tech, bool clearQueue)
        {
            return new NativeProposal(WorldContractIds.ResearchProposal,
                NativeProposalCausalKeys.Next(WorldContractIds.ResearchProposal),
                Codec.Encode(new ResearchProposal(tech?.Id, clearQueue)));
        }
    }
}
