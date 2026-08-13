using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionClientAppliedCheckpointStorePath
    {
        public string CurrentPath { get; }
        public string PreviousPath { get; }
        public string StagingPath { get; }

        public ProductionClientAppliedCheckpointStorePath(
            string currentPath,
            string previousPath,
            string stagingPath)
        {
            CurrentPath = Normalize(currentPath, nameof(currentPath));
            PreviousPath = Normalize(previousPath, nameof(previousPath));
            StagingPath = Normalize(stagingPath, nameof(stagingPath));
            if (string.Equals(CurrentPath, PreviousPath, StringComparison.Ordinal)
                || string.Equals(CurrentPath, StagingPath, StringComparison.Ordinal)
                || string.Equals(PreviousPath, StagingPath, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Client checkpoint paths must be distinct.",
                    nameof(previousPath));
            }
            string currentDirectory = Path.GetDirectoryName(CurrentPath);
            if (!string.Equals(
                    currentDirectory,
                    Path.GetDirectoryName(PreviousPath),
                    StringComparison.Ordinal)
                || !string.Equals(
                    currentDirectory,
                    Path.GetDirectoryName(StagingPath),
                    StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Client checkpoint paths must share one directory.",
                    nameof(previousPath));
            }
        }

        private static string Normalize(string path, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A checkpoint path is required.", parameterName);
            return Path.GetFullPath(path);
        }
    }

    public sealed class ProductionClientAppliedCheckpointStore
        : IClientAppliedCheckpointStore
    {
        private readonly object _gate = new object();
        private readonly ProductionClientAppliedCheckpointStorePath _paths;
        private readonly ClientAppliedCheckpointCodec _codec;

        public ProductionClientAppliedCheckpointStore(
            ProductionClientAppliedCheckpointStorePath paths)
            : this(paths, new ClientAppliedCheckpointCodec())
        {
        }

        public ProductionClientAppliedCheckpointStore(
            ProductionClientAppliedCheckpointStorePath paths,
            ClientAppliedCheckpointCodec codec)
        {
            _paths = paths ?? throw new ArgumentNullException(nameof(paths));
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
        }

        public ProductionClientAppliedCheckpointStore(
            string currentPath,
            string previousPath,
            string stagingPath,
            ClientAppliedCheckpointCodec codec)
            : this(
                new ProductionClientAppliedCheckpointStorePath(
                    currentPath,
                    previousPath,
                    stagingPath),
                codec)
        {
        }

        public ClientCheckpointReadResult Read(ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                bool currentExists = File.Exists(_paths.CurrentPath);
                if (currentExists)
                {
                    ClientAppliedCheckpoint current = ReadExactFile(
                        _paths.CurrentPath,
                        identity,
                        "current");
                    return ClientCheckpointReadResult.FoundCheckpoint(current);
                }

                if (File.Exists(_paths.PreviousPath))
                {
                    ClientAppliedCheckpoint previous = ReadExactFile(
                        _paths.PreviousPath,
                        identity,
                        "previous");
                    return ClientCheckpointReadResult.FoundCheckpoint(previous);
                }

                return ClientCheckpointReadResult.Missing();
            }
        }

        public ClientCheckpointCommitResult Commit(
            long expectedRevision,
            ClientAppliedCheckpoint checkpoint)
        {
            if (expectedRevision < 0)
                throw new ArgumentOutOfRangeException(nameof(expectedRevision));
            if (checkpoint == null)
                throw new ArgumentNullException(nameof(checkpoint));
            if (expectedRevision == long.MaxValue)
            {
                return ClientCheckpointCommitResult.Rejected(
                    "Client checkpoint revision cannot advance beyond Int64.MaxValue.");
            }

            lock (_gate)
            {
                ClientAppliedCheckpoint current = ReadCurrentForCommit();
                if (current != null)
                {
                    if (!current.Identity.ExactlyEquals(checkpoint.Identity))
                    {
                        return ClientCheckpointCommitResult.Rejected(
                            "Client checkpoint identity CAS failed.");
                    }
                    if (current.ExactlyEquals(checkpoint))
                        return ClientCheckpointCommitResult.AlreadyCommitted(current);
                    if (current.Revision != expectedRevision)
                    {
                        return ClientCheckpointCommitResult.Rejected(
                            "Client checkpoint revision CAS failed.");
                    }
                }
                else if (expectedRevision != 0)
                {
                    return ClientCheckpointCommitResult.Rejected(
                        "Client checkpoint is missing for the requested revision.");
                }

                if (checkpoint.Revision != expectedRevision + 1)
                {
                    return ClientCheckpointCommitResult.Rejected(
                        "Client checkpoint revision must advance exactly once.");
                }

                ImmutablePayload encoded = _codec.Encode(checkpoint);
                WriteAndVerifyStaging(encoded, checkpoint);
                ReplaceCurrentAtomically();
                ClientAppliedCheckpoint committed = ReadExactFile(
                    _paths.CurrentPath,
                    checkpoint.Identity,
                    "current");
                if (!committed.ExactlyEquals(checkpoint))
                {
                    throw new InvalidDataException(
                        "Client checkpoint atomic replacement did not preserve bytes.");
                }
                return ClientCheckpointCommitResult.Committed(committed);
            }
        }

        public void DiscardForeign(ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                ClientAppliedCheckpoint current;
                try
                {
                    current = ReadCurrentForCommit();
                }
                catch (InvalidDataException)
                {
                    // Undecodable is foreign by definition -- it cannot be the
                    // session we are about to run, and nothing can commit over
                    // it. Drop it rather than wedge every future join.
                    current = null;
                    DeleteBothSlots();
                    return;
                }
                if (current != null && current.Identity.ExactlyEquals(identity))
                    return;
                DeleteBothSlots();
            }
        }

        private void DeleteBothSlots()
        {
            if (File.Exists(_paths.CurrentPath))
                File.Delete(_paths.CurrentPath);
            if (File.Exists(_paths.PreviousPath))
                File.Delete(_paths.PreviousPath);
            if (File.Exists(_paths.StagingPath))
                File.Delete(_paths.StagingPath);
        }

        public void Clear(ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            lock (_gate)
            {
                ClientAppliedCheckpoint current = ReadCurrentForCommit();
                ClientAppliedCheckpoint previous = null;
                if (File.Exists(_paths.PreviousPath))
                {
                    previous = ReadExactFile(
                        _paths.PreviousPath,
                        identity,
                        "previous");
                }
                if (current != null && !current.Identity.ExactlyEquals(identity))
                {
                    throw new InvalidDataException(
                        "Client checkpoint clear identity does not match current.");
                }
                if (File.Exists(_paths.CurrentPath))
                    File.Delete(_paths.CurrentPath);
                if (File.Exists(_paths.PreviousPath))
                {
                    if (previous == null)
                        throw new InvalidDataException(
                            "Client checkpoint previous backup is invalid.");
                    File.Delete(_paths.PreviousPath);
                }
                if (File.Exists(_paths.StagingPath))
                    File.Delete(_paths.StagingPath);
            }
        }

        private ClientAppliedCheckpoint ReadCurrentForCommit()
        {
            if (!File.Exists(_paths.CurrentPath))
                return null;
            ImmutablePayload bytes = ReadBytes(_paths.CurrentPath, "current");
            if (!_codec.TryDecode(bytes, out ClientAppliedCheckpoint checkpoint, out string failure))
                throw new InvalidDataException("Client checkpoint current is invalid: " + failure);
            return checkpoint;
        }

        private ClientAppliedCheckpoint ReadExactFile(
            string path,
            ClientAppliedCheckpointIdentity identity,
            string slot)
        {
            ImmutablePayload bytes = ReadBytes(path, slot);
            if (!_codec.TryDecode(bytes, out ClientAppliedCheckpoint checkpoint, out string failure))
            {
                throw new InvalidDataException(
                    "Client checkpoint " + slot + "is invalid: " + failure);
            }
            if (!checkpoint.Identity.ExactlyEquals(identity))
            {
                throw new ClientCheckpointIdentityMismatchException(
                    "Client checkpoint " + slot + "identity does not match.");
            }
            return checkpoint;
        }

        private static ImmutablePayload ReadBytes(string path, string slot)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception exception) when (
                exception is IOException || exception is UnauthorizedAccessException)
            {
                throw new IOException(
                    "Client checkpoint " + slot + "could not be read.",
                    exception);
            }
            if (bytes.Length == 0)
                throw new InvalidDataException("Client checkpoint " + slot + "is empty.");
            return new ImmutablePayload(bytes);
        }

        private void WriteAndVerifyStaging(
            ImmutablePayload encoded,
            ClientAppliedCheckpoint expected)
        {
            string directory = Path.GetDirectoryName(_paths.StagingPath);
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(
                _paths.StagingPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.Read,
                4096,
                FileOptions.WriteThrough))
            {
                byte[] bytes = encoded.ToArray();
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            ImmutablePayload staged = ReadBytes(_paths.StagingPath, "staging");
            string failure = string.Empty;
            bool decodedSuccessfully = _codec.TryDecode(
                staged,
                out ClientAppliedCheckpoint decoded,
                out failure);
            if (!staged.Equals(encoded)
                || !decodedSuccessfully
                || !decoded.ExactlyEquals(expected))
            {
                throw new InvalidDataException(
                    "Client checkpoint staging verification failed: " + failure);
            }
        }

        private void ReplaceCurrentAtomically()
        {
            if (File.Exists(_paths.CurrentPath))
            {
                File.Replace(
                    _paths.StagingPath,
                    _paths.CurrentPath,
                    _paths.PreviousPath,
                    true);
            }
            else
            {
                File.Move(_paths.StagingPath, _paths.CurrentPath);
            }
        }

        private sealed class ClientCheckpointIdentityMismatchException
            : IOException
        {
            internal ClientCheckpointIdentityMismatchException(string message)
                : base(message)
            {
            }
        }
    }
}
