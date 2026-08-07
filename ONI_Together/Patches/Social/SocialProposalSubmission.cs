using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using UnityEngine;

namespace ONI_Together.Patches.Social
{
    internal static class SocialProposalSubmission
    {
        private static long _nextCausalSequence;

        internal static bool ShouldRunOriginal<TProposal>(
            HarmonyIngressBinding ingress,
            ProposalRegistryId proposalId,
            TProposal proposal)
            where TProposal : ICommandProposal
        {
            if (proposal == null) throw new ArgumentNullException(nameof(proposal));
            return NativeHarmonyBootstrap.ShouldRunOriginal(
                ingress ?? throw new ArgumentNullException(nameof(ingress)),
                () => new NativeProposal(
                    proposalId,
                    NextCausalKey(proposalId),
                    new SocialProposalCodec<TProposal>().Encode(proposal)));
        }

        internal static bool TryCapture(
            GameObject gameObject,
            CommandScope scope,
            out SyncTargetId target)
        {
            return NativeWorldProposalTargetCapture.TryCapture(
                gameObject, scope, out target);
        }

        internal static SocialHarmonyIngressBindings RequireBindings()
        {
            if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
                    out SocialHarmonyIngressBindings bindings))
                throw new InvalidOperationException(
                    "Exact Native Social Harmony ingress bindings are unavailable.");
            return bindings;
        }

        private static string NextCausalKey(ProposalRegistryId proposalId)
        {
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException("Social proposal sequence overflowed.");
            return proposalId.Value + ":" + sequence.ToString(CultureInfo.InvariantCulture);
        }
    }
}
