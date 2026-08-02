using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Persistence;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionClientCheckpointStoreOwner
    {
        public string InstallScopedPath { get; }
        public IClientAppliedCheckpointStore Store { get; }

        internal ProductionClientCheckpointStoreOwner(
            string installScopedPath,
            ClientAppliedCheckpointCodec codec)
        {
            if (string.IsNullOrWhiteSpace(installScopedPath))
                throw new ArgumentException(
                    "An install-scoped checkpoint path is required.",
                    nameof(installScopedPath));
            if (codec == null) throw new ArgumentNullException(nameof(codec));
            InstallScopedPath = Path.GetFullPath(installScopedPath);
            string directory = Path.Combine(
                InstallScopedPath,
                "ONI_Together",
                "ClientCheckpoints");
            Store = new ProductionClientAppliedCheckpointStore(
                new ProductionClientAppliedCheckpointStorePath(
                    Path.Combine(directory, "current.bin"),
                    Path.Combine(directory, "previous.bin"),
                    Path.Combine(directory, "staging.bin")),
                codec);
        }
    }
}
