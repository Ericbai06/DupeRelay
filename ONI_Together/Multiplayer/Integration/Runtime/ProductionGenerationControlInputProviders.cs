using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class P13FreshHostControlInputsFactory
        : IP13FreshHostControlInputsFactory
    {
        private readonly P13GenerationDependencies _dependencies;

        public P13FreshHostControlInputsFactory(
            P13GenerationDependencies dependencies)
        {
            _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));
        }

        public P13CanonicalGenerationInputs Create(FreshHostGenesisResult result)
        {
            if (result?.Seed?.Position == null
                || result.PublishedArtifact?.Manifest?.PrefixAnchor == null
                || result.Seed.Snapshot?.Manifest?.PrefixAnchor == null
                || result.TickStart == null || result.TickCompletion == null
                || result.TickCompletion.RequiredJournalCommitment == null
                || result.RetainedTail?.Anchor == null)
            {
                throw new ArgumentException(
                    "Fresh control inputs require the exact sealed genesis result.",
                    nameof(result));
            }
            CanonicalEpochGeneration generation =
                result.Seed.Position.CanonicalGeneration;
            if (generation.Value <= 0
                || result.PublishedArtifact.Manifest.PrefixAnchor.CanonicalGeneration
                    != generation
                || result.Seed.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration
                    != generation
                || result.TickStart.CanonicalGeneration != generation
                || result.TickCompletion.CanonicalGeneration != generation
                || result.TickCompletion.RequiredJournalCommitment.CanonicalGeneration
                    != generation
                || result.RetainedTail.Anchor.CanonicalGeneration != generation)
            {
                throw new ArgumentException(
                    "Fresh control inputs have mismatched canonical generation identity.",
                    nameof(result));
            }
            return new P13CanonicalGenerationInputs(generation, _dependencies);
        }
    }

    public sealed class P13ClientControlInputsSource
        : IP13ClientControlInputsSource
    {
        private readonly P13GenerationDependencies _dependencies;

        public P13ClientControlInputsSource(P13GenerationDependencies dependencies)
        {
            _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));
        }

        public P13CanonicalGenerationInputs Create(
            AuthenticatedClientSessionPreload preload)
        {
            if (preload?.Snapshot?.Manifest?.PrefixAnchor == null
                || preload.Projection?.InitialCheckpoint == null
                || preload.Projection.TailReplayTarget == null)
            {
                throw new ArgumentException(
                    "Client control inputs require the exact authenticated snapshot.",
                    nameof(preload));
            }
            CanonicalEpochGeneration generation = preload.Snapshot.Manifest
                .PrefixAnchor.CanonicalGeneration;
            if (generation.Value <= 0
                || preload.Projection.InitialCheckpoint.AppliedReceipt
                    .CanonicalGeneration != generation
                || preload.Projection.InitialCheckpoint.ReceivedCommitment
                    .CanonicalGeneration != generation
                || preload.Projection.TailReplayTarget.CanonicalGeneration != generation)
            {
                throw new ArgumentException(
                    "Client control inputs have mismatched canonical generation identity.",
                    nameof(preload));
            }
            return new P13CanonicalGenerationInputs(generation, _dependencies);
        }
    }
}
