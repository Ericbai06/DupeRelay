using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// Persists full sealed snapshots in a bounded directory. Only checkpoints
    /// sealed in this store instance's current session may be read for recovery;
    /// files left by a previous process are never promoted to trusted state.
    /// </summary>
    public sealed class CanonicalRecoveryCheckpointStore
    {
        private readonly object _gate = new object();
        private readonly string _directory;
        private readonly CanonicalSnapshotCodec _codec;
        private readonly List<Entry> _entries = new List<Entry>();

        public CanonicalRecoveryCheckpointStore(string directory, CanonicalSnapshotCodec codec)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("A recovery checkpoint directory is required.", nameof(directory));
            _directory = Path.GetFullPath(directory);
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
        }

        public bool TryPersist(SealedCanonicalArtifact artifact, out string failure)
        {
            if (artifact == null) throw new ArgumentNullException(nameof(artifact));
            lock (_gate)
            {
                failure = string.Empty;
                string temporary = null;
                try
                {
                    ImmutablePayload encoded = _codec.Encode(artifact.Snapshot);
                    foreach (Entry entry in _entries)
                    {
                        if (entry.Generation != artifact.SnapshotGeneration) continue;
                        if (entry.Digest.Equals(encoded.Digest)) return true;
                        throw new InvalidOperationException("Checkpoint generation is already retained.");
                    }
                    Directory.CreateDirectory(_directory);
                    RemovePendingFiles();
                    string destination = SelectDestination();
                    temporary = destination + ".pending";
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        byte[] bytes = encoded.ToArray();
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    var readback = new ImmutablePayload(File.ReadAllBytes(temporary));
                    if (!readback.Digest.Equals(encoded.Digest)
                        || !_codec.TryDecode(readback, out CanonicalSnapshot decoded, out failure)
                        || !_codec.Encode(decoded).Equals(encoded))
                        throw new InvalidDataException("Recovery checkpoint readback failed: " + failure);
                    // Reuse the oldest slot once full. Atomic replacement never
                    // publishes a fourth checkpoint and leaves the old file in
                    // place on failure, so no delete/rollback window is needed.
                    if (File.Exists(destination))
                        File.Replace(temporary, destination, null);
                    else
                        File.Move(temporary, destination);
                    temporary = null;
                    _entries.RemoveAll(entry => string.Equals(entry.Path, destination, StringComparison.Ordinal));
                    _entries.Add(new Entry(artifact.SnapshotGeneration, destination, encoded.Digest, encoded.Length));
                    if (_entries.Count > SealedArtifactLifecycle.MaximumTrustedCheckpoints)
                        _entries.RemoveAt(0);
                    return true;
                }
                catch (Exception error) when (IsStorageFailure(error))
                {
                    failure = error.Message;
                    return false;
                }
                finally
                {
                    if (temporary != null)
                    {
                        try { File.Delete(temporary); }
                        catch (Exception error) when (IsStorageFailure(error))
                        {
                            failure += " Temporary checkpoint cleanup failed: " + error.Message;
                        }
                    }
                }
            }
        }

        public bool TryRead(SnapshotGeneration generation, out CanonicalSnapshot snapshot, out string failure)
        {
            lock (_gate)
            {
                snapshot = null;
                failure = "Checkpoint is not sealed in this session.";
                foreach (Entry entry in _entries)
                {
                    if (entry.Generation != generation) continue;
                    try
                    {
                        if (new FileInfo(entry.Path).Length != entry.Length)
                            throw new InvalidDataException("Recovery checkpoint length changed.");
                        var encoded = new ImmutablePayload(File.ReadAllBytes(entry.Path));
                        if (!encoded.Digest.Equals(entry.Digest))
                            throw new InvalidDataException("Recovery checkpoint digest changed.");
                        return _codec.TryDecode(encoded, out snapshot, out failure);
                    }
                    catch (Exception error) when (IsStorageFailure(error))
                    {
                        failure = error.Message;
                        return false;
                    }
                }
                return false;
            }
        }

        public void ResetSession()
        {
            lock (_gate)
                _entries.Clear();
        }

        private string SelectDestination()
        {
            string[] existing = Directory.GetFiles(_directory, "recovery-*.checkpoint");
            if (existing.Length > SealedArtifactLifecycle.MaximumTrustedCheckpoints)
                throw new InvalidOperationException("Recovery directory already exceeds its three-checkpoint limit.");
            var retained = new HashSet<string>(StringComparer.Ordinal);
            foreach (Entry entry in _entries) retained.Add(entry.Path);
            Array.Sort(existing, StringComparer.Ordinal);
            // A new session overwrites old-session slots without importing their
            // trust or increasing the total number of checkpoint files.
            foreach (string path in existing)
                if (!retained.Contains(path)) return path;
            if (existing.Length == SealedArtifactLifecycle.MaximumTrustedCheckpoints)
                return _entries[0].Path;
            return Path.Combine(_directory,
                "recovery-" + Guid.NewGuid().ToString("N") + ".checkpoint");
        }

        private void RemovePendingFiles()
        {
            foreach (string path in Directory.GetFiles(_directory, "recovery-*.checkpoint.pending"))
                File.Delete(path);
        }

        private static bool IsStorageFailure(Exception error)
            => error is IOException || error is InvalidDataException
                || error is UnauthorizedAccessException
                || error is ArgumentException || error is InvalidOperationException;

        private sealed class Entry
        {
            internal readonly SnapshotGeneration Generation;
            internal readonly string Path;
            internal readonly ImmutableDigest Digest;
            internal readonly int Length;

            internal Entry(SnapshotGeneration generation, string path, ImmutableDigest digest, int length)
            {
                Generation = generation;
                Path = path;
                Digest = digest;
                Length = length;
            }
        }
    }
}
