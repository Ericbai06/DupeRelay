using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Client.Joining
{
    /// <summary>
    /// What a client does with a canonical join point it is asked to execute.
    /// </summary>
    /// <remarks>
    /// A live peer at the join-point tick owes the same reload the host owes,
    /// and a joiner replaying the journal tail owes nothing: it is already
    /// loading exactly the bytes the join point names, by the ordinary join
    /// path. Told apart by execution mode, which is the only thing that
    /// distinguishes them at this seam.
    /// </remarks>
    public interface IClientJoinPointReloadDriver
    {
        /// <summary>
        /// Parks this client's tick loop and begins the reload of the named
        /// artifact. Returns an empty string on success and the reason
        /// otherwise; the reason becomes the command's refusal detail.
        /// </summary>
        string BeginJoinPointReload(CanonicalJoinPointIdentity joinPoint);

        /// <summary>
        /// The canonical generation this client is bound to, or null when it
        /// is not yet bound to one.
        /// </summary>
        CanonicalEpochGeneration? BoundCanonicalGeneration { get; }

        /// <summary>
        /// The snapshot generation of the bytes this client loaded to join.
        /// </summary>
        /// <remarks>
        /// Host-allocated, not local: the value comes from the admission's
        /// SnapshotTransfer.Manifest.SnapshotGeneration, which is the sealed
        /// artifact's own generation as minted by
        /// CanonicalSnapshotTransferVerifier.CreateExactTransfer. So it names
        /// the same bytes on both peers and can be compared against a join
        /// point's, which a per-process counter could not.
        /// </remarks>
        SnapshotGeneration LoadedSnapshotGeneration { get; }
    }

    /// <summary>
    /// Holds the process-lived control slot for one client session, and stands
    /// in for the runtime until the runtime exists.
    /// </summary>
    /// <remarks>
    /// The slot has to be bound where every client-scoped object is made, which
    /// is before the runtime that will drive the reload has been constructed.
    /// The indirection is one field, and an unbound driver is a named refusal
    /// rather than a null dereference.
    ///
    /// <see cref="Release"/> is not optional. A permanent binding that outlived
    /// its session is the recorded failure of this exact slot: the next host's
    /// authority coordinator found it still bound and its assembly failed
    /// closed. ReleaseExact is used so a slot already taken by someone else is
    /// left alone.
    /// </remarks>
    public sealed class ClientCanonicalControlBinding
        : IClientJoinPointReloadDriver
    {
        private readonly object _gate = new object();
        private readonly CanonicalControlExecutionSlot _slot;
        private readonly ClientCanonicalControlExecutionSink _sink;
        private IClientJoinPointReloadDriver _driver;

        public ClientCanonicalControlBinding(
            CanonicalControlExecutionSlot slot)
        {
            _slot = slot ?? throw new ArgumentNullException(nameof(slot));
            _sink = new ClientCanonicalControlExecutionSink(this);
            _slot.Bind(_sink);
        }

        public void BindDriver(IClientJoinPointReloadDriver driver)
        {
            if (driver == null) throw new ArgumentNullException(nameof(driver));
            lock (_gate)
            {
                if (_driver != null)
                    throw new InvalidOperationException(
                        "A client join-point reload driver is already bound.");
                _driver = driver;
            }
        }

        public void Release() => _slot.ReleaseExact(_sink);

        public string BeginJoinPointReload(CanonicalJoinPointIdentity joinPoint)
        {
            IClientJoinPointReloadDriver driver;
            lock (_gate) driver = _driver;
            return driver == null
                ? "the client session runtime is not bound to the control slot"
                : driver.BeginJoinPointReload(joinPoint);
        }

        public CanonicalEpochGeneration? BoundCanonicalGeneration
        {
            get
            {
                IClientJoinPointReloadDriver driver;
                lock (_gate) driver = _driver;
                return driver?.BoundCanonicalGeneration;
            }
        }

        /// <summary>
        /// Zero while no runtime is bound, which no join point can name:
        /// CanonicalJoinPointIdentity refuses a snapshot generation of zero at
        /// construction, so an unbound binding can never look like a match.
        /// </summary>
        public SnapshotGeneration LoadedSnapshotGeneration
        {
            get
            {
                IClientJoinPointReloadDriver driver;
                lock (_gate) driver = _driver;
                return driver == null
                    ? default
                    : driver.LoadedSnapshotGeneration;
            }
        }
    }

    /// <summary>
    /// The client half of the canonical control plane.
    /// </summary>
    /// <remarks>
    /// There was no client binding at all: the slot is bound by
    /// HostAuthorityCoordinator.BindCanonicalControlExecution and by the fresh
    /// genesis executor's scoped BindTemporary, both host-side. A client
    /// nevertheless holds every control registration -- one frozen registry
    /// serves both roles -- so a control command reaching a client hit
    /// RequireBound's throw and became Terminal(HandlerThrew), a session
    /// stopped with a C# type name for a cause.
    ///
    /// Cut and RESTORE stay refusals here, but named ones:
    /// CommandExecutionResult.Failure maps to Freeze(HandlerRejected) rather
    /// than Terminal(HandlerThrew), so the log says what the client was asked
    /// to do instead of which exception it threw.
    /// </remarks>
    public sealed class ClientCanonicalControlExecutionSink
        : ICanonicalControlExecutionSink
    {
        private readonly object _gate = new object();
        private readonly IClientJoinPointReloadDriver _driver;

        public ClientCanonicalControlExecutionSink(
            IClientJoinPointReloadDriver driver)
        {
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        }

        public CommandExecutionResult ExecuteCut(
            CanonicalCutPayload payload,
            CommandExecutionContext context)
            => Refuse("A client cannot execute a canonical CUT.");

        public CommandExecutionResult ExecuteRestore(
            CanonicalRestorePayload payload,
            CommandExecutionContext context)
            => Refuse("A client cannot execute a canonical RESTORE.");

        public CommandExecutionResult ExecuteJoinPoint(
            CanonicalJoinPointPayload payload,
            CommandExecutionContext context)
        {
            lock (_gate)
            {
                string mismatch = Mismatch(payload, context);
                if (mismatch.Length != 0) return Refuse(mismatch);

                // Above every branch below, because every branch below accepts.
                // The mark used to sit on the one branch that reloads, and the
                // two branches that accept and do nothing -- a joiner replaying
                // the tail, and a joiner already running the join point's own
                // bytes -- returned Success without it. Those are the branches
                // a joiner actually takes, so the peer that most needs the
                // anchor was the one peer that never had it: it reported 0
                // while the host reported the join-point tick, and every
                // canonical retention budget downstream ranks its window from
                // that number. Two peers ranking from different anchors keep
                // rows for different seals, and a paired comparison of those
                // rows compares different windows.
                //
                // This is the third time this one coordinate has been recorded
                // from too few places -- a per-process snapshot count, then a
                // NoteExecuted with a single caller so the host read 0, now a
                // client accept path that skipped it -- so it is written once,
                // at the point acceptance is decided, rather than once per
                // branch. A branch added below cannot forget it, and
                // ClientCanonicalControlSinkContractTests drives every accept
                // path and fails on an anchor of 0.
                //
                // Also above the reload refusal further down, exactly as
                // before: a client that validated the join point and then could
                // not begin its reload has accepted it and is about to freeze,
                // and a mark on a peer that is stopping costs nothing while a
                // second call site would cost the property this placement has.
                Multiplayer.GameBridge.Native.Simulation
                    .CanonicalJoinPointObservation.NoteExecuted(
                        payload.JoinPoint.CanonicalGeneration.Value,
                        payload.JoinPoint.JoinPointTick);

                // A joiner replaying the tail is already loading these bytes by
                // the ordinary join path, and its snapshot anchor is the
                // join-point tick itself. Reloading again would be a second
                // scene swap for the same instant, and parking its tick loop
                // would park a client that has not reached Gameplay yet.
                if (context.Mode != CommandExecutionMode.Live)
                {
                    ProductionLog.Log(
                        "[join-point] replayed join point at tick "
                        + payload.JoinPoint.JoinPointTick
                        + " digest " + payload.JoinPoint.ArtifactDigest.ToHex()
                        + "; this client is already loading those bytes.");
                    return CommandExecutionResult.Success;
                }

                // The same joiner, one moment later. Execution mode alone does
                // not cover it: whether the join-point frame lands inside the
                // tail replay or arrives as a live authority frame after Ready
                // depends only on where the admission's tail target fell, and
                // in the live case the identical client would park and then be
                // refused -- Freeze(HandlerRejected) -- for having no channel
                // to deliver bytes it is already running.
                //
                // The snapshot generation settles it, and it is the one field
                // that can: it is host-allocated and travels in the admission,
                // so "the generation I loaded" and "the generation this join
                // point names" are the same number for the same bytes.
                if (_driver.LoadedSnapshotGeneration
                    == payload.JoinPoint.SnapshotGeneration)
                {
                    ProductionLog.Log(
                        "[join-point] live join point at tick "
                        + payload.JoinPoint.JoinPointTick
                        + " names snapshot generation "
                        + payload.JoinPoint.SnapshotGeneration
                        + ", which is the one this client joined on; nothing to"
                        + " reload.");
                    return CommandExecutionResult.Success;
                }

                ProductionLog.Log(
                    "[join-point] executing at tick "
                    + payload.JoinPoint.JoinPointTick
                    + " sequence " + payload.JoinPoint.JoinPointSequence
                    + " snapshotGeneration "
                    + payload.JoinPoint.SnapshotGeneration
                    + " digest " + payload.JoinPoint.ArtifactDigest.ToHex());
                string refusal = _driver.BeginJoinPointReload(payload.JoinPoint);
                if (!string.IsNullOrEmpty(refusal))
                    return Refuse(
                        "The client could not begin its join-point reload: "
                        + refusal);
                return CommandExecutionResult.Success;
            }
        }

        /// <summary>
        /// Why this join point is not one this client may execute, or empty.
        /// </summary>
        /// <remarks>
        /// Checked against the client's own epoch and against the command it is
        /// executing inside, not against anything the payload says about
        /// itself: a payload that agrees with itself is exactly what a stale or
        /// foreign join point looks like.
        /// </remarks>
        private string Mismatch(
            CanonicalJoinPointPayload payload,
            CommandExecutionContext context)
        {
            if (payload?.JoinPoint == null)
                return "The join-point payload is absent.";
            if (context?.Command == null)
                return "The join-point execution context is absent.";
            CanonicalJoinPointIdentity joinPoint = payload.JoinPoint;
            ONIScheduledCommand command = context.Command;
            if (joinPoint.ProtocolVersion != ProtocolCompatibility.Current)
                return "The join point was cut for another protocol version.";
            if (command.CanonicalGeneration != joinPoint.CanonicalGeneration
                || command.Tick != joinPoint.JoinPointTick
                || command.Sequence != joinPoint.JoinPointSequence)
                return "The join-point payload does not describe the command "
                    + "carrying it.";
            if (command.Kind != CommandKind.ControlJoinPoint
                || command.Scope != CommandScope.Global
                || !command.Target.Equals(SyncTargetId.Global())
                || !command.SourcePeer.Equals(LogicalPeerId.HostSystem)
                || !command.RegistryId.Equals(
                    ControlCommandContracts.JoinPointRegistrationId))
                return "The join-point command is not a global host control "
                    + "command.";
            CanonicalEpochGeneration? bound = _driver.BoundCanonicalGeneration;
            if (!bound.HasValue)
                return "This client is not bound to a canonical generation.";
            if (bound.Value != joinPoint.CanonicalGeneration)
                return "The join point belongs to canonical generation "
                    + joinPoint.CanonicalGeneration + " and this client is on "
                    + bound.Value + ".";
            return string.Empty;
        }

        private static CommandExecutionResult Refuse(string detail)
        {
            ProductionLog.LogError("[join-point] " + detail);
            return CommandExecutionResult.Failure(detail);
        }
    }
}
