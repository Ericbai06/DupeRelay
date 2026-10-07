namespace ONI_Together.HeadlessTests;

internal static class RoomReloadChannelFixture
{
    internal const string Source = """
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    // Access adapter only: the production factory defines every schema/size limit.
    internal static class SnapshotTransferCodec
    {
        internal static CanonicalSnapshotCodec CreateSnapshotCodec()
            => (CanonicalSnapshotCodec)typeof(ONI_Together.Multiplayer.Common.Session.SnapshotTransferCodec)
                .GetMethod("CreateSnapshotCodec", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
    }

    public static class RoomReloadChannelFixtureRunner
    {
        private static readonly RoomReloadCodec Codec = new RoomReloadCodec();
        public static void Run()
        {
            MultiClientBarriers(3);
            MultiClientBarriers(5);
            OutOfOrderAndAuthenticatedIdentity();
            ReplacedCarrierIsNotAnAcknowledgement();
            AbsoluteTimeoutAndRetry();
            InFlightRetryAndCallbackDeadlines();
            ReentrantPumpAndExceptionRecovery();
            ChangedHostCarrierPausesClient();
        }

        private sealed class World : IRoomReloadWorld
        {
            internal readonly Room Room;
            internal readonly bool Host;
            internal readonly List<Action<string>> Loads = new List<Action<string>>();
            internal readonly List<RoomReloadIdentity> LoadedIdentities = new List<RoomReloadIdentity>();
            internal readonly List<CanonicalSnapshot> LoadedSnapshots = new List<CanonicalSnapshot>();
            internal readonly List<RoomReloadIdentity> HostIdentities = new List<RoomReloadIdentity>();
            internal int Prepared, HostLoads, Released, Closed, Completed, Pauses;
            internal bool Ready = true;
            internal string LastPause = "";
            internal Action ProgressHook, HostBeginHook;
            internal readonly long CurrentTick = 60, CurrentSequence = 8;
            internal World(Room room, bool host) { Room = room; Host = host; }
            public bool IsHost => Host;
            public CanonicalEpochGeneration? Generation => new CanonicalEpochGeneration(4);
            public bool TryPrepareClient(RoomReloadIdentity identity, out string failure)
            {
                Check(identity.CanonicalGeneration == Generation && identity.Tick == CurrentTick
                    && identity.Sequence == CurrentSequence, "prepare changed the current simulation boundary");
                Prepared++;
                failure = "";
                return true;
            }
            public string BeginClientReload(RoomReloadIdentity identity, CanonicalSnapshot snapshot, Action<string> completed)
            {
                Check(identity.CanonicalGeneration == Generation && identity.Tick == CurrentTick
                    && identity.Sequence == CurrentSequence, "client rolled back or advanced to a different generation");
                Check(SnapshotTransferCodec.CreateSnapshotCodec().Encode(snapshot).Equals(Room.SnapshotBytes),
                    "client reload did not receive the host's complete current S");
                LoadedIdentities.Add(identity); LoadedSnapshots.Add(snapshot); Loads.Add(completed);
                return "";
            }
            public bool ReleaseClient(RoomReloadIdentity identity)
            {
                Check(LoadedIdentities.Last().Equals(identity), "release changed the loaded identity");
                Released++;
                return true;
            }
            public string BeginHostReload(SealedCanonicalArtifact artifact, RoomReloadIdentity identity)
            {
                Check(ReferenceEquals(artifact, Room.Artifact) && artifact.PrefixAnchor.CutTick == CurrentTick
                    && artifact.PrefixAnchor.CutSequence == CurrentSequence
                    && artifact.PrefixAnchor.CanonicalGeneration == Generation,
                    "host reload replaced S, rolled back progress, or changed epoch");
                HostLoads++; HostIdentities.Add(identity); HostBeginHook?.Invoke();
                return "";
            }
            public bool JoiningPeersReady => Ready;
            public void CloseHostQuorum() { Closed++; }
            public void ReportProgress(string stage, int completed, int total)
            { Check(completed >= 0 && completed <= total, "invalid progress"); ProgressHook?.Invoke(); }
            public void CompletePresentation() { Completed++; }
            public void Pause(string reason) { Pauses++; LastPause = reason; }
            internal void CompleteLoad(int index = -1)
            { Loads[index < 0 ? Loads.Count - 1 : index](""); }
        }

        private sealed class Envelope
        {
            internal int Owner;
            internal NativeTransportCarrier Carrier;
            internal WirePayload Payload;
            internal byte[] NativeWire;
            internal RoomReloadPacket Packet;
        }
        private sealed class Sender : INativeTransportSender
        {
            private readonly Room _room;
            private readonly int _owner;
            internal Sender(Room room, int owner) { _room = room; _owner = owner; }
            public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
            {
                Check(Codec.TryDecode(payload.CanonicalBytes, out var packet, out var error), error);
                Check(payload.Category == (packet.Kind == RoomReloadPacketKind.Snapshot
                    ? WirePayloadCategory.SnapshotTransfer : WirePayloadCategory.SessionControl), "incorrect wire category");
                Check(NativeIngress.TryEncode(payload, out byte[] nativeWire), "actual native framing rejected reload packet");
                var envelope = new Envelope { Owner = _owner, Carrier = carrier, Payload = payload, NativeWire = nativeWire, Packet = packet };
                _room.Pending.Add(envelope); _room.Sent.Add(envelope);
                return NativeTransportSendResult.Published;
            }
        }

        private sealed class ChannelIngress : ICanonicalWireIngress
        {
            private readonly NetworkRoomReloadChannel _channel;
            internal ChannelIngress(NetworkRoomReloadChannel channel) { _channel = channel; }
            public CanonicalWireIngressResult Receive(ImmutablePayload bytes, TrustedTransportIdentity source)
                => _channel.Receive(bytes, source) ? CanonicalWireIngressResult.Applied : CanonicalWireIngressResult.Rejected;
        }

        private sealed class Room
        {
            internal double Time;
            internal int Arms;
            internal readonly List<Envelope> Pending = new List<Envelope>(), Sent = new List<Envelope>();
            internal readonly NetworkSessionTransportDirectory HostDirectory = new NetworkSessionTransportDirectory();
            internal readonly NetworkSessionTransportDirectory[] ClientDirectories;
            internal readonly TrustedTransportIdentity[] Peers, Authorities;
            internal readonly NativeTransportCarrier[] PeerCarriers, HostCarriers;
            internal readonly HostPeerAuthorityLease[] Leases;
            internal readonly NetworkRoomReloadChannel Host;
            internal readonly NetworkRoomReloadChannel[] Clients;
            internal readonly NativeIngress HostIngress;
            internal readonly NativeIngress[] ClientIngresses;
            internal readonly World HostWorld;
            internal readonly World[] Worlds;
            internal readonly SealedCanonicalArtifact Artifact;
            internal readonly AppliedSimulationReceipt Receipt;
            internal readonly ImmutablePayload SnapshotBytes;
            internal Room(int count)
            {
                var generation = new CanonicalEpochGeneration(4);
                var digest = StableDigest.Sha256(new byte[] { 4, 60, 8 });
                var commitment = new JournalPrefixCommitment(generation, 9, 8, digest);
                var anchor = new CommandPrefixAnchor(generation, 60, 8, 9, commitment);
                var payload = new ImmutablePayload(new byte[] { 1, 2, 3, 4 });
                var request = new CanonicalSnapshotCaptureRequest("current-S", "fixture-build", anchor,
                    new ProposalRegistryFingerprint(digest), new SyncRegistryFingerprint(digest));
                var state = new CanonicalDeterministicSnapshotState(payload, payload, payload, payload,
                    new NativeSimulationState(5, payload), payload, payload);
                var snapshot = CanonicalSnapshot.Create(request, new CanonicalSnapshotCaptureSections(payload, state));
                Artifact = new SealedArtifactLifecycle().CreateTransferHandoff().PublishTransferred(snapshot, new SnapshotGeneration(7));
                SnapshotBytes = SnapshotTransferCodec.CreateSnapshotCodec().Encode(snapshot);
                Receipt = new AppliedSimulationReceipt(new LogicalPeerId("host"), generation, 60, 8, digest, commitment);
                HostWorld = new World(this, true);
                Host = new NetworkRoomReloadChannel(() => HostDirectory, new Sender(this, -1), HostWorld, () => Time);
                HostIngress = new NativeIngress(new ChannelIngress(Host));
                Clients = new NetworkRoomReloadChannel[count]; Worlds = new World[count];
                ClientIngresses = new NativeIngress[count];
                ClientDirectories = new NetworkSessionTransportDirectory[count];
                Peers = new TrustedTransportIdentity[count]; Authorities = new TrustedTransportIdentity[count];
                PeerCarriers = new NativeTransportCarrier[count]; HostCarriers = new NativeTransportCarrier[count];
                Leases = new HostPeerAuthorityLease[count];
                for (int index = 0; index < count; index++)
                {
                    Peers[index] = new TrustedTransportIdentity((ulong)(100 + index), false, 1, 4);
                    Authorities[index] = new TrustedTransportIdentity(7, true, 1, 4);
                    PeerCarriers[index] = Authenticate(HostDirectory, Peers[index], out var binding);
                    ClientDirectories[index] = new NetworkSessionTransportDirectory();
                    HostCarriers[index] = Authenticate(ClientDirectories[index], Authorities[index], out _);
                    var peer = new LogicalPeerId(Peers[index].AuthenticatedSenderId.ToString());
                    var revision = new PeerLeaseRevision(1);
                    var readyBinding = new ReadyHandoffBinding(LeaseBinding.FromTrustedConnection(binding), revision,
                        "cap-" + index, "barrier-" + index, "tail-" + index);
                    var applied = new AppliedSimulationReceipt(peer, generation, 60, 8, digest, commitment);
                    var proof = new ReadyHandoffProof(peer, readyBinding, "current-S", applied, commitment);
                    var ready = new ReadyHandoffRecord(proof, new ReadyHandoffRevision(1),
                        new ReadyCommitToken(new ImmutablePayload(new byte[] { 1 })), ReadyHandoffStage.Committed);
                    Leases[index] = new HostPeerAuthorityLease(peer, binding, revision, readyBinding,
                        new TailAcceptedCursor(peer, revision, commitment), applied, ready, HostPeerLeaseStage.Live);
                    Worlds[index] = new World(this, false);
                    int slot = index;
                    Clients[index] = new NetworkRoomReloadChannel(() => ClientDirectories[slot],
                        new Sender(this, index), Worlds[index], () => Time);
                    ClientIngresses[index] = new NativeIngress(new ChannelIngress(Clients[index]));
                }
            }
            internal bool Begin() => Host.TryBeginHost(Artifact, Receipt, Leases, () => { Arms++; return true; });
            internal void PumpClients() { foreach (var client in Clients) client.Pump(); }
            internal bool HostLoaded(int index = -1)
                => Host.NoteHostLoaded(HostWorld.HostIdentities[index < 0 ? HostWorld.HostIdentities.Count - 1 : index]);
            internal void Deliver(Func<Envelope, bool> select = null)
            {
                Envelope[] selected = Pending.Where(value => select == null || select(value)).ToArray();
                foreach (var envelope in selected)
                {
                    Pending.Remove(envelope);
                    if (envelope.Owner < 0)
                    {
                        int target = Array.FindIndex(Peers, peer => peer.AuthenticatedSenderId == envelope.Carrier.Identity.AuthenticatedSenderId);
                        Check(target >= 0, "unknown broker destination");
                        Check(ClientIngresses[target].Dispatch(envelope.NativeWire, Authorities[target]) == CanonicalWireIngressResult.Applied,
                            "client rejected authenticated " + envelope.Packet.Kind);
                    }
                    else Check(HostIngress.Dispatch(envelope.NativeWire, Peers[envelope.Owner]) == CanonicalWireIngressResult.Applied,
                        "host rejected authenticated " + envelope.Packet.Kind);
                }
            }
            internal void PrepareAndLoad()
            {
                Check(Begin(), "could not begin current-cut reload");
                Host.Pump(); Deliver(value => value.Owner < 0);
                PumpClients(); Deliver(value => value.Owner >= 0);
                Host.Pump(); Deliver(value => value.Owner < 0);
                PumpClients();
                Check(Worlds.All(world => world.Loads.Count == 1) && HostWorld.HostLoads == 1,
                    "prepared room did not begin exactly one reload per member");
            }
            internal void AssertCarriersUnchanged()
            {
                for (int index = 0; index < Clients.Length; index++)
                {
                    Check(HostDirectory.TryResolveHostPeerCarrier(Peers[index], out var carrier)
                        && ReferenceEquals(carrier, PeerCarriers[index]), "host carrier or client identity was replaced");
                    Check(ClientDirectories[index].TryResolveClientHostCarrier(out var hostCarrier)
                        && ReferenceEquals(hostCarrier, HostCarriers[index]), "client host carrier was replaced");
                    Check(HostDirectory.TryResolveHostPeer(Leases[index].Peer, Leases[index].Binding, out var peer)
                        && peer.Identity.AuthenticatedSenderId == Peers[index].AuthenticatedSenderId,
                        "authenticated player id changed during reload");
                }
            }
        }

        private static void MultiClientBarriers(int count)
        {
            var room = new Room(count);
            Check(room.Begin() && !room.Begin() && room.Arms == 1,
                "multiple hello requests armed more than one shared boundary");
            room.Host.Pump();
            room.Deliver(value => value.Owner < 0 && value.Carrier.Identity.AuthenticatedSenderId != room.Peers.Last().AuthenticatedSenderId);
            room.PumpClients(); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(room.HostWorld.HostLoads == 0 && !room.Sent.Any(value => value.Packet.Kind == RoomReloadPacketKind.Snapshot),
                "host reloaded or transferred S before every existing client prepared");
            room.Deliver(value => value.Owner < 0); room.PumpClients(); room.Deliver(value => value.Owner >= 0);
            room.Host.Pump();
            Check(room.HostWorld.HostLoads == 1 && room.Sent.Count(value => value.Packet.Kind == RoomReloadPacketKind.Snapshot) == count,
                "prepared cohort did not receive exactly one complete S per client");
            room.Deliver(value => value.Owner < 0); room.PumpClients();
            Check(room.HostLoaded(), "host load callback was not accepted");
            foreach (var world in room.Worlds.Take(count - 1)) world.CompleteLoad();
            room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(room.HostWorld.Closed == 0 && !room.Sent.Any(value => value.Packet.Kind == RoomReloadPacketKind.Release),
                "one held client load did not hold the entire room");
            room.HostWorld.Ready = false;
            room.Worlds.Last().CompleteLoad(); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(!room.Sent.Any(value => value.Packet.Kind == RoomReloadPacketKind.Release) && room.HostWorld.Closed == 0,
                "existing clients released before joining peers completed Ready");
            room.HostWorld.Ready = true; room.Host.Pump();
            room.Deliver(value => value.Owner < 0);
            room.Deliver(value => value.Owner >= 0 && value.Owner != count - 1);
            room.Host.Pump();
            Check(room.HostWorld.Closed == 0 && room.Host.IsActive && room.Worlds.All(world => world.Released == 1),
                "missing Released acknowledgement did not retain the host simulation fence");
            room.Deliver(value => value.Owner == count - 1); room.Host.Pump(); room.Host.Pump();
            Check(room.HostWorld.Closed == 1 && room.HostWorld.Completed == 1 && !room.Host.IsActive
                && room.Worlds.All(world => world.Loads.Count == 1 && world.Completed == 1 && world.Pauses == 0),
                "fully confirmed room did not complete exactly once");
            Check(room.Arms == 1 && room.HostWorld.HostLoads == 1, "normal reload repeated the authority cut or host load");
            room.AssertCarriersUnchanged();
        }

        private static void OutOfOrderAndAuthenticatedIdentity()
        {
            var room = new Room(3);
            Check(room.Begin(), "begin"); room.Host.Pump();
            var prepare = room.Sent.First().Packet;
            byte[] forged = (byte[])room.Sent.First().NativeWire.Clone();
            forged[5] = (byte)WirePayloadCategory.SnapshotTransfer;
            Check(room.ClientIngresses[0].Dispatch(forged, room.Authorities[0]) == CanonicalWireIngressResult.Rejected,
                "native dispatch accepted forged snapshot category on a control packet");
            Check(!NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.SnapshotTransfer, Codec.Encode(prepare)), out _),
                "native egress accepted forged snapshot category on a control packet");
            var snapshot = Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Snapshot, prepare.Identity, room.SnapshotBytes));
            Check(NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.SnapshotTransfer, snapshot), out byte[] nativeSnapshot),
                "snapshot framing failed");
            forged = (byte[])nativeSnapshot.Clone(); forged[5] = (byte)WirePayloadCategory.SessionControl;
            Check(room.ClientIngresses[0].Dispatch(forged, room.Authorities[0]) == CanonicalWireIngressResult.Rejected,
                "native dispatch accepted forged control category on a snapshot packet");
            Check(room.ClientIngresses[0].Dispatch(nativeSnapshot, room.Authorities[0]) == CanonicalWireIngressResult.Applied,
                "out-of-order snapshot not buffered");
            room.Clients[0].Pump();
            Check(room.Worlds[0].Prepared == 0 && room.Worlds[0].Loads.Count == 0,
                "snapshot alone authorized a local world reload");
            Check(!room.Clients[0].Receive(snapshot, new TrustedTransportIdentity(9, true, 1, 4)), "foreign host supplied snapshot");
            byte[] corrupted = snapshot.ToArray(); corrupted[corrupted.Length - 1] ^= 1;
            Check(!room.Clients[1].Receive(new ImmutablePayload(corrupted), room.Authorities[1]), "corrupt snapshot digest accepted");
            var prepareBytes = Codec.Encode(prepare);
            Check(room.Clients[0].Receive(prepareBytes, room.Authorities[0]), "prepare after snapshot rejected");
            room.Clients[0].Pump();
            Check(room.Worlds[0].Prepared == 1 && room.Worlds[0].Loads.Count == 1,
                "correct prepare did not unlock its buffered exact S");
            Check(room.Clients[0].Receive(prepareBytes, room.Authorities[0])
                && room.Clients[0].Receive(snapshot, room.Authorities[0]), "same identity duplicates must be idempotent");
            room.Clients[0].Pump();
            Check(room.Worlds[0].Loads.Count == 1, "duplicate snapshot repeated native load");
            var wrongOperation = CopyIdentity(prepare.Identity, operation: Guid.NewGuid().ToString("N"));
            var wrongDigest = CopyIdentity(prepare.Identity, digest: StableDigest.Sha256(new byte[] { 97 }));
            foreach (var identity in new[] { wrongOperation, wrongDigest })
            {
                Check(!room.Clients[0].Receive(Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Prepare, identity)),
                    room.Authorities[0]), "same round mismatched operation/digest replaced client state");
                Check(!room.Host.Receive(Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Prepared, identity)),
                    room.Peers[0]), "host counted wrong operation/digest toward quorum");
            }
            var prepared = Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Prepared, prepare.Identity));
            Check(!room.Host.Receive(prepared, new TrustedTransportIdentity(999, false, 1, 4))
                && !room.Host.Receive(prepared, new TrustedTransportIdentity(100, false, 2, 4)),
                "foreign or stale carrier acknowledgement counted");
        }

        private static void ReplacedCarrierIsNotAnAcknowledgement()
        {
            var room = new Room(3); room.PrepareAndLoad(); room.HostLoaded();
            room.Worlds[0].CompleteLoad(); room.Worlds[1].CompleteLoad();
            room.Deliver(value => value.Owner >= 0);
            var identity = room.Sent.First().Packet.Identity;
            var loaded = Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Loaded, identity));
            var replacement = new TrustedTransportIdentity(room.Peers[2].AuthenticatedSenderId, false, 2, 4);
            var newCarrier = Authenticate(room.HostDirectory, replacement, out _);
            Check(!ReferenceEquals(newCarrier, room.PeerCarriers[2]), "fixture did not replace carrier");
            Check(!room.Host.Receive(loaded, room.Peers[2]) && !room.Host.Receive(loaded, replacement),
                "old or replacement connection counted as the departing reload participant");
            room.HostWorld.Ready = false; room.Host.Pump();
            Check(room.HostWorld.Closed == 0 && !room.Sent.Any(value => value.Packet.Kind == RoomReloadPacketKind.Release),
                "replacement connection bypassed joining-peer readiness");
            room.HostWorld.Ready = true; room.Host.Pump();
            Check(room.Pending.Where(value => value.Packet.Kind == RoomReloadPacketKind.Release)
                .All(value => value.Carrier.Identity.AuthenticatedSenderId != replacement.AuthenticatedSenderId),
                "new carrier inherited a release intended for its departed predecessor");
            room.Deliver(value => value.Owner < 0); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(room.HostWorld.Closed == 1 && room.Worlds[2].Released == 0,
                "authenticated departure failed to release surviving members only");
        }

        private static void AbsoluteTimeoutAndRetry()
        {
            var room = new Room(3); room.PrepareAndLoad(); room.HostLoaded();
            RoomReloadIdentity original = room.Sent.First().Packet.Identity;
            var prepared = Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Prepared, original));
            foreach (double time in new[] { 100d, 300d, 599d })
            {
                room.Time = time;
                Check(room.Host.Receive(prepared, room.Peers[0]), "duplicate Prepared should remain idempotent");
                room.Host.Pump();
                Check(room.HostWorld.Pauses == 0, "host timeout fired early");
            }
            room.Time = 600; room.Host.Pump();
            Check(room.HostWorld.Pauses == 1 && room.HostWorld.Closed == 0,
                "duplicate acknowledgements extended the absolute host deadline");
            room.Deliver(value => value.Owner < 0 && value.Packet.Kind == RoomReloadPacketKind.Failure);
            Check(room.Worlds.All(world => world.Pauses == 1), "host timeout did not pause every client");
            foreach (var world in room.Worlds) world.CompleteLoad(0);
            Check(!room.Pending.Any(value => value.Packet.Kind == RoomReloadPacketKind.Loaded),
                "late successful callback revived timed-out reload");
            room.Pending.Clear(); room.Time = 601;
            Check(room.Host.TryRetryHost(room.Leases), "failed same-S reload could not retry");
            room.Host.Pump();
            var next = room.Pending.First().Packet.Identity;
            Check(next.Round > original.Round && next.OperationId != original.OperationId
                && next.SnapshotGeneration == original.SnapshotGeneration
                && next.CanonicalGeneration == original.CanonicalGeneration
                && next.SnapshotDigest.Equals(original.SnapshotDigest) && next.Sequence == original.Sequence
                && next.Tick == original.Tick && room.Arms == 1,
                "retry changed S, rolled back progress, changed epoch, or armed a second marker");
            Check(!room.Host.Receive(prepared, room.Peers[0]), "previous-round acknowledgement counted in retry");
            room.Deliver(value => value.Owner < 0);
            Check(!room.Clients[0].Receive(Codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Prepare, original)), room.Authorities[0]),
                "previous-round prepare replaced retry");
            room.PumpClients(); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            room.Deliver(value => value.Owner < 0); room.PumpClients();
            Check(!room.Host.NoteHostLoaded(original) && !room.Host.ReportHostFailure(original, "late old host failure"),
                "previous-round host callback voted for or failed the current round");
            Check(room.HostWorld.Pauses == 1 && room.HostLoaded(), "current-round host completion was not accepted");
            foreach (var world in room.Worlds) world.CompleteLoad(0);
            Check(!room.Pending.Any(value => value.Packet.Kind == RoomReloadPacketKind.Loaded),
                "previous-round callbacks completed current native loads");
            foreach (var world in room.Worlds) world.CompleteLoad(1);
            room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            room.Deliver(value => value.Owner < 0); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(room.HostWorld.Closed == 1 && room.HostWorld.HostLoads == 2 && room.Arms == 1,
                "same-S retry did not complete exactly one new load and original cut");
            room.AssertCarriersUnchanged();
        }

        private static void InFlightRetryAndCallbackDeadlines()
        {
            var room = new Room(3); room.PrepareAndLoad();
            RoomReloadIdentity original = room.HostWorld.HostIdentities.Single();
            room.Time = 600; room.Host.Pump();
            Check(room.HostWorld.Pauses == 1 && !room.Host.TryRetryHost(room.Leases)
                && room.HostWorld.HostLoads == 1 && room.Arms == 1,
                "timed-out in-flight host load allowed an overlapping native reload");
            Check(room.Host.NoteHostLoaded(original) && room.HostWorld.Closed == 0
                && room.HostWorld.Pauses == 1,
                "matching failed-round callback did not clear in-flight state without completing the room");
            room.Deliver(value => value.Owner < 0 && value.Packet.Kind == RoomReloadPacketKind.Failure);
            foreach (var world in room.Worlds) world.CompleteLoad(0);
            room.Pending.Clear(); room.Time = 601;
            Check(room.Host.TryRetryHost(room.Leases), "finished old host load did not permit retry");
            room.Host.Pump();
            RoomReloadIdentity next = room.Pending.First().Packet.Identity;
            Check(next.Round > original.Round && next.SnapshotDigest.Equals(original.SnapshotDigest),
                "in-flight retry changed snapshot or reused its old round");
            Check(!room.Host.NoteHostLoaded(original)
                && !room.Host.ReportHostFailure(original, "late previous load failure"),
                "previous host callback mutated retry preparation");
            room.Deliver(value => value.Owner < 0); room.PumpClients(); room.Deliver(value => value.Owner >= 0);
            room.Host.Pump(); room.Deliver(value => value.Owner < 0); room.PumpClients();
            Check(!room.Host.NoteHostLoaded(original) && room.HostWorld.HostLoads == 2,
                "old callback cleared or completed the retry native operation");
            Check(room.HostLoaded(), "retry host load not accepted");
            foreach (var world in room.Worlds) world.CompleteLoad(1);
            room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            room.Deliver(value => value.Owner < 0); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(room.HostWorld.Closed == 1 && room.Arms == 1, "in-flight retry failed to complete its original cut");

            // Callback delivery can run before the next frame's Pump. Both native
            // completion paths must enforce their own absolute deadline.
            var lateHost = new Room(3); lateHost.PrepareAndLoad(); lateHost.Time = 600;
            Check(lateHost.HostLoaded() && lateHost.HostWorld.Pauses == 1
                && lateHost.HostWorld.Closed == 0
                && !lateHost.Sent.Any(value => value.Packet.Kind == RoomReloadPacketKind.Release),
                "late host callback completed before Pump sampled its deadline");
            var lateClient = new Room(3); lateClient.PrepareAndLoad(); lateClient.Time = 600;
            lateClient.Worlds[0].CompleteLoad();
            Check(lateClient.Worlds[0].Pauses == 1
                && !lateClient.Pending.Any(value => value.Owner == 0 && value.Packet.Kind == RoomReloadPacketKind.Loaded),
                "late client callback acknowledged before Pump sampled its deadline");
        }

        private static void ReentrantPumpAndExceptionRecovery()
        {
            var room = new Room(3);
            Check(room.Begin(), "reentrant fixture could not begin");
            int progressCalls = 0, hostBeginCalls = 0;
            room.HostWorld.ProgressHook = () => { progressCalls++; room.Host.Pump(); };
            room.HostWorld.HostBeginHook = () => { hostBeginCalls++; room.Host.Pump(); };
            for (int index = 0; index < room.Clients.Length; index++)
            {
                int current = index;
                room.Worlds[index].ProgressHook = () => room.Clients[current].Pump();
            }
            room.Host.Pump(); room.Deliver(value => value.Owner < 0);
            room.PumpClients(); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            room.Deliver(value => value.Owner < 0); room.PumpClients(); room.HostLoaded();
            foreach (var world in room.Worlds) world.CompleteLoad();
            room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            room.Deliver(value => value.Owner < 0); room.Deliver(value => value.Owner >= 0); room.Host.Pump();
            Check(hostBeginCalls == 1 && room.HostWorld.HostLoads == 1 && room.HostWorld.Closed == 1
                && progressCalls > 0 && progressCalls < 50 && room.Worlds.All(world => world.Loads.Count == 1),
                "synchronous progress or native-load callback reentry repeated a load or prevented the next ordinary pump");
            foreach (var kind in new[] { RoomReloadPacketKind.Prepare, RoomReloadPacketKind.Snapshot, RoomReloadPacketKind.Release })
                Check(room.Sent.Count(value => value.Owner < 0 && value.Packet.Kind == kind) == 3,
                    "synchronous pump reentry duplicated " + kind + " packets");

            var failed = new Room(3);
            Check(failed.Begin(), "exception fixture could not begin");
            failed.HostWorld.ProgressHook = () =>
            {
                failed.HostWorld.ProgressHook = null;
                failed.Host.Pump();
                throw new InvalidOperationException("fixture progress failure");
            };
            bool threw = false;
            try { failed.Host.Pump(); }
            catch (InvalidOperationException error) when (error.Message == "fixture progress failure") { threw = true; }
            Check(threw, "fixture did not exercise the pump finally path");
            failed.Host.Pump(); failed.Deliver(value => value.Owner < 0);
            failed.PumpClients(); failed.Deliver(value => value.Owner >= 0); failed.Host.Pump();
            failed.Deliver(value => value.Owner < 0); failed.PumpClients(); failed.HostLoaded();
            foreach (var world in failed.Worlds) world.CompleteLoad();
            failed.Deliver(value => value.Owner >= 0); failed.Host.Pump();
            failed.Deliver(value => value.Owner < 0); failed.Deliver(value => value.Owner >= 0); failed.Host.Pump();
            Check(failed.HostWorld.Closed == 1 && failed.HostWorld.HostLoads == 1
                && failed.Sent.Count(value => value.Owner < 0 && value.Packet.Kind == RoomReloadPacketKind.Prepare) == 3,
                "exception left the reentry guard latched or repeated already-sent preparation");
        }

        private static void ChangedHostCarrierPausesClient()
        {
            var room = new Room(3); room.PrepareAndLoad();
            Authenticate(room.ClientDirectories[0], new TrustedTransportIdentity(7, true, 2, 4), out _);
            room.Clients[0].Pump();
            Check(room.Worlds[0].Pauses == 1 && room.Worlds[0].Released == 0,
                "client host carrier replacement did not retain recovery pause");
            room.Worlds[0].CompleteLoad();
            Check(!room.Pending.Any(value => value.Owner == 0 && value.Packet.Kind == RoomReloadPacketKind.Loaded),
                "stale native completion acknowledged under a replacement host connection");
        }

        private static NativeTransportCarrier Authenticate(NetworkSessionTransportDirectory directory,
            TrustedTransportIdentity identity, out ConnectionBinding binding)
        {
            object native = new object();
            var carrier = new NativeTransportCarrier(identity, native);
            Check(directory.TryRegisterCarrier(carrier), "carrier registration failed");
            binding = new ConnectionBinding("test", "room", new ConnectionGeneration(identity.ConnectionGeneration),
                identity.AuthenticatedSenderId.ToString());
            bool bound = (bool)typeof(NetworkSessionTransportDirectory)
                .GetMethod(identity.SenderIsHost ? "BindClientHost" : "BindHostPeer", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(directory, new object[] { new AuthenticatedTransportConnection(identity, binding, native) });
            Check(bound, "authenticated connection binding failed");
            return carrier;
        }
        private static RoomReloadIdentity CopyIdentity(RoomReloadIdentity source, string operation = null, ImmutableDigest digest = null)
            => new RoomReloadIdentity(operation ?? source.OperationId, source.Round, source.CanonicalGeneration,
                source.SnapshotGeneration, source.Tick, source.Sequence, source.StateHash, source.RequiredCommitment,
                digest ?? source.SnapshotDigest);
        private static void Check(bool condition, string detail)
        { if (!condition) throw new InvalidOperationException(detail); }
    }
}
""";
}
