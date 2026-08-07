using System;
using System.Security.Cryptography;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionFreshHostGenerationEntropySource
        : IFreshHostGenerationEntropySource
    {
        public SealedHostGenerationEntropy Create()
        {
            var bytes = new byte[SealedHostGenerationEntropy.Bytes];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create())
                random.GetBytes(bytes);
            return new SealedHostGenerationEntropy(
                new ImmutablePayload(bytes));
        }
    }

    public sealed class FreshHostGenesisArtifactPort
        : IFreshHostGenesisArtifactPort
    {
        private readonly IInitialHostArtifactCapturePort _capture;

        public FreshHostGenesisArtifactPort(
            IInitialHostArtifactCapturePort capture)
            => _capture = capture ?? throw new ArgumentNullException(nameof(capture));

        public SealedCanonicalArtifact CaptureAndPublish(
            CanonicalSnapshotCaptureRequest request,
            SnapshotGeneration snapshotGeneration)
            => _capture.CaptureAndPublishInitialArtifact(
                request ?? throw new ArgumentNullException(nameof(request)),
                snapshotGeneration);
    }

}
