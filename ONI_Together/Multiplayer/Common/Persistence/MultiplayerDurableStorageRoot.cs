using System;
using System.IO;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    /// <summary>
    /// The install-scoped durable storage root every persistent owner writes under.
    /// It is captured once at the single production entry and threaded through the
    /// construction graph as a typed input. No composition seam may discover this
    /// path by calling the host engine, so the whole production root stays
    /// constructible outside a running game.
    /// </summary>
    public sealed class MultiplayerDurableStorageRoot
    {
        public string InstallScopedPath { get; }

        public MultiplayerDurableStorageRoot(string installScopedPath)
        {
            if (string.IsNullOrWhiteSpace(installScopedPath))
                throw new ArgumentException(
                    "An install-scoped durable storage root is required.",
                    nameof(installScopedPath));
            string resolved;
            try
            {
                resolved = Path.GetFullPath(installScopedPath);
            }
            catch (Exception exception)
            {
                throw new ArgumentException(
                    "The install-scoped durable storage root is not a resolvable path.",
                    nameof(installScopedPath),
                    exception);
            }
            if (!Path.IsPathRooted(resolved))
                throw new ArgumentException(
                    "The install-scoped durable storage root must be absolute.",
                    nameof(installScopedPath));
            InstallScopedPath = resolved;
        }
    }
}
