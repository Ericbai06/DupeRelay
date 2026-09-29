using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public sealed class EntityLifecycleTarget : IResolvedSyncTarget
    {
        public SyncTargetId TargetId { get; }
        public EntityLifecycleIdentity Identity { get; }
        public PlannedCreationTarget PlannedCreation { get; }
        public ResolvedEntityTarget Existing { get; }

        private EntityLifecycleTarget(
            SyncTargetId targetId,
            EntityLifecycleIdentity identity,
            PlannedCreationTarget plannedCreation,
            ResolvedEntityTarget existing)
        {
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            PlannedCreation = plannedCreation;
            Existing = existing;
        }

        internal static EntityLifecycleTarget ForCreation(PlannedCreationTarget target)
            => new(target.TargetId, target.Identity, target, null);

        internal static EntityLifecycleTarget ForExisting(ResolvedEntityTarget target)
            => new(target.TargetId, target.Identity, null, target);

        public bool IsCreation => PlannedCreation != null;
    }

    public sealed class EntityLifecycleTargetResolver
        : ISyncTargetResolver<EntityLifecycleCommand, EntityLifecycleTarget>
    {
        private readonly IEntityLifecycleOperationLookup _lookup;
        private readonly INativeTargetHandlePort _nativeTargets;

        public EntityLifecycleTargetResolver(
            IEntityLifecycleOperationLookup lookup,
            INativeTargetHandlePort nativeTargets)
        {
            _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public bool TryResolve(
            EntityLifecycleCommand payload,
            SyncTargetId target,
            out EntityLifecycleTarget resolvedTarget,
            out TargetResolutionFailure failure)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (payload.Identity.Descriptor.Family == EntityFamily.Minion)
                return Fail(TargetResolutionFailure.ScopeMismatch,
                    out resolvedTarget, out failure);
            if (target.Scope != CommandScope.Entity)
                return Fail(TargetResolutionFailure.ScopeMismatch,
                    out resolvedTarget, out failure);
            if (!payload.Identity.ToTarget(target.Scope).Equals(target))
                return Fail(TargetResolutionFailure.RevisionMismatch,
                    out resolvedTarget, out failure);

            if (payload.Operation == EntityLifecycleOperation.Create)
            {
                resolvedTarget = EntityLifecycleTarget.ForCreation(
                    new PlannedCreationTarget(
                        target,
                        payload.Identity,
                        new ExpectedBindingDescriptor(payload.Identity)));
                failure = TargetResolutionFailure.None;
                return true;
            }
            if (payload.Operation != EntityLifecycleOperation.BindExisting
                && payload.Operation != EntityLifecycleOperation.ApplyState
                && payload.Operation != EntityLifecycleOperation.Tombstone)
            {
                return Fail(TargetResolutionFailure.ScopeMismatch,
                    out resolvedTarget, out failure);
            }

            IdentityLookupResult lookup = _lookup.Lookup(payload.Operation, target);
            failure = Map(lookup.Status);
            if (failure != TargetResolutionFailure.None
                || lookup.Identity == null
                || !lookup.Identity.Equals(payload.Identity))
            {
                resolvedTarget = null;
                if (failure == TargetResolutionFailure.None)
                    failure = TargetResolutionFailure.RevisionMismatch;
                return false;
            }
            var existing = new ResolvedEntityTarget(target, lookup.Identity);
            failure = _nativeTargets.ValidateBoundTarget(existing);
            if (failure != TargetResolutionFailure.None)
            {
                resolvedTarget = null;
                return false;
            }
            resolvedTarget = EntityLifecycleTarget.ForExisting(existing);
            return true;
        }

        private static TargetResolutionFailure Map(IdentityLookupStatus status)
            => status switch
            {
                IdentityLookupStatus.Found => TargetResolutionFailure.None,
                IdentityLookupStatus.Missing => TargetResolutionFailure.Missing,
                IdentityLookupStatus.RevisionMismatch => TargetResolutionFailure.RevisionMismatch,
                IdentityLookupStatus.Tombstoned => TargetResolutionFailure.Tombstoned,
                IdentityLookupStatus.ScopeMismatch => TargetResolutionFailure.ScopeMismatch,
                _ => throw new ArgumentOutOfRangeException(nameof(status))
            };

        private static bool Fail(
            TargetResolutionFailure reason,
            out EntityLifecycleTarget target,
            out TargetResolutionFailure failure)
        {
            target = null;
            failure = reason;
            return false;
        }
    }

    public sealed class EntityLifecycleCommandExecutor
        : ITypedCommandExecutor<EntityLifecycleCommand, EntityLifecycleTarget>
    {
        private readonly LifecycleRegistry _lifecycles;
        private readonly IDestructionCoordinator _destruction;
        private readonly EntityMaterializerRegistry _materializers;

        public EntityLifecycleCommandExecutor(
            LifecycleRegistry lifecycles,
            IDestructionCoordinator destruction,
            EntityMaterializerRegistry materializers)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _destruction = destruction
                ?? throw new ArgumentNullException(nameof(destruction));
            _materializers = materializers
                ?? throw new ArgumentNullException(nameof(materializers));
        }

        public CommandExecutionResult Execute(
            EntityLifecycleCommand payload,
            EntityLifecycleTarget resolvedTarget,
            CommandExecutionContext context)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (resolvedTarget == null)
                throw new ArgumentNullException(nameof(resolvedTarget));
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (payload.Operation == EntityLifecycleOperation.BindExisting)
            {
                if (resolvedTarget.IsCreation)
                    return CommandExecutionResult.Failure(
                        "Entity restore binding requires an existing target.");
                _lifecycles.BindAfterNativeRestore(
                    payload.Identity,
                    new ExpectedBindingDescriptor(payload.Identity));
                return CommandExecutionResult.Success;
            }
            if (payload.Operation == EntityLifecycleOperation.Tombstone)
            {
                if (resolvedTarget.IsCreation)
                    return CommandExecutionResult.Failure(
                        "Entity tombstoning requires an existing target.");
                _destruction.Destroy(payload.Identity, resolvedTarget.Existing);
                return CommandExecutionResult.Success;
            }
            if (payload.Operation == EntityLifecycleOperation.ApplyState
                && resolvedTarget.IsCreation)
                return CommandExecutionResult.Failure(
                    "Entity state application requires an existing target.");
            return _materializers.Execute(payload, resolvedTarget, context);
        }
    }

    public static class EntityLifecycleContractIds
    {
        public static readonly RegistryId Command =
            new("entity.lifecycle.command.v1");
    }

    public sealed class EntityLifecycleExecutionCatalog
    {
        private readonly IEntityLifecycleCommandCodec _codec;
        private readonly EntityLifecycleTargetResolver _resolver;
        private readonly EntityLifecycleCommandExecutor _executor;
        private readonly NativeMutationGate _mutationGate;

        public EntityLifecycleExecutionCatalog(
            LifecycleRegistry lifecycles,
            INativeTargetHandlePort nativeTargets,
            EntityMaterializerRegistry materializers,
            NativeMutationGate mutationGate,
            IDestructionCoordinator destruction)
        {
            _codec = new EntityLifecycleCommandCodec();
            _resolver = new EntityLifecycleTargetResolver(
                lifecycles ?? throw new ArgumentNullException(nameof(lifecycles)),
                nativeTargets ?? throw new ArgumentNullException(nameof(nativeTargets)));
            _executor = new EntityLifecycleCommandExecutor(
                lifecycles,
                destruction ?? throw new ArgumentNullException(nameof(destruction)),
                materializers ?? throw new ArgumentNullException(nameof(materializers)));
            _mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
            materializers.RegisterLifecycleMaterializers();
        }

        public void Register(SyncRegistryBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));
            var descriptor = new SyncCommandDescriptor(
                "entity.lifecycle.execute.v1",
                "entity.lifecycle.execution.v1",
                "entity.lifecycle.binding.v1/native.2025.759664");
            var bindings = new SyncHandlerBinding<EntityLifecycleCommand, EntityLifecycleTarget>(
                AuthorityPolicy.HostOnly,
                new SyncPayloadBinding<EntityLifecycleCommand>(
                    new SyncCodecBinding<EntityLifecycleCommand>(
                        "entity.lifecycle.command.binary.v1", _codec)),
                new SyncExecutionBinding<EntityLifecycleCommand, EntityLifecycleTarget>(
                    new SyncTargetBinding<EntityLifecycleCommand, EntityLifecycleTarget>(
                        "entity.lifecycle.target.v1", _resolver),
                    new SyncExecutorBinding<EntityLifecycleCommand, EntityLifecycleTarget>(
                        "entity.lifecycle.executor.v1",
                        new NativeMutationCommandExecutor<
                            EntityLifecycleCommand, EntityLifecycleTarget>(
                            _mutationGate, _executor))));
            builder.Add(new SyncRegistration<EntityLifecycleCommand, EntityLifecycleTarget>(
                new SyncRegistrationIdentity(
                    EntityLifecycleContractIds.Command,
                    CommandKind.EntityLifecycle,
                    CommandScope.Entity),
                descriptor,
                bindings));
        }
    }

    /// <summary>
    /// Turns an entity descriptor into the canonical bytes an
    /// <see cref="EntityLifecycleCommand"/> carries, and back.
    /// </summary>
    /// <remarks>
    /// The two families are at different stages and it is worth saying which.
    /// ElementResource is complete in both directions: a native spawn is
    /// captured, ProductionHostNativeCommandPlanner encodes the descriptor into
    /// a Create command, the journal carries it, and
    /// ElementResourceEntityLifecycleMaterializer decodes and materializes it
    /// on every peer.
    ///
    /// GenericPrefab has the whole consumer half -- registry route, native
    /// adapter, materializer, decoder, and four contract suites pinning them --
    /// and no producer, because nothing classifies a generic prefab spawn as a
    /// host native capture. <see cref="EncodeGenericPrefab"/> therefore has no
    /// caller today and is not dead: it is the seam the producer will call.
    /// Writing that producer means adding a HostNativeReceiverClassification
    /// value and the matching branch in ProductionHostNativeCommandPlanner, and
    /// nothing else -- everything downstream of the encode already exists.
    /// WiredSeamContractTests refuses either direction disappearing on its own.
    /// </remarks>
    public static class EntityLifecycleDescriptorPayloadCodec
    {
        private const int SchemaVersion = 1;
        private const int MaximumStringBytes = 16384;

        public static ImmutablePayload EncodeGenericPrefab(GenericPrefabDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            WriteString(writer, descriptor.PrefabId);
            WritePosition(writer, descriptor.Position);
            WriteRotation(writer, descriptor.Rotation);
            writer.Write(descriptor.IsNativeRequired);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        public static ImmutablePayload EncodeElementResource(ElementResourceDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            WriteString(writer, descriptor.ElementId);
            WritePosition(writer, descriptor.Position);
            writer.Write(descriptor.Mass);
            writer.Write(descriptor.Temperature);
            writer.Write(descriptor.DiseaseIndex);
            writer.Write(descriptor.DiseaseCount);
            writer.Write(descriptor.PreventMerge);
            writer.Write(descriptor.ForceCopyElement);
            writer.Write(descriptor.ForceTemperature);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        internal static GenericPrefabDescriptor DecodeGenericPrefab(
            ImmutablePayload payload, EntityLifecycleIdentity identity)
        {
            using var reader = Open(payload);
            RequireSchema(reader);
            string prefabId = ReadString(reader);
            WorldPosition position = ReadPosition(reader);
            WorldRotation rotation = ReadRotation(reader);
            bool nativeRequired = reader.ReadBoolean();
            RequireEnd(reader);
            return new GenericPrefabDescriptor(
                prefabId, position, rotation, nativeRequired, identity);
        }

        internal static ElementResourceDescriptor DecodeElementResource(
            ImmutablePayload payload, EntityLifecycleIdentity identity)
        {
            using var reader = Open(payload);
            RequireSchema(reader);
            string elementId = ReadString(reader);
            WorldPosition position = ReadPosition(reader);
            float mass = reader.ReadSingle();
            float temperature = reader.ReadSingle();
            byte diseaseIndex = reader.ReadByte();
            int diseaseCount = reader.ReadInt32();
            bool preventMerge = reader.ReadBoolean();
            bool forceCopyElement = reader.ReadBoolean();
            bool forceTemperature = reader.ReadBoolean();
            RequireEnd(reader);
            return new ElementResourceDescriptor(
                elementId, position, mass, temperature, diseaseIndex, diseaseCount,
                preventMerge, forceCopyElement, forceTemperature, identity);
        }

        private static BinaryReader Open(ImmutablePayload payload)
        {
            if (payload == null || payload.Length > EntityLifecycleCommandCodec.MaximumBytes)
                throw new InvalidDataException("Entity lifecycle descriptor is missing or oversized.");
            return new BinaryReader(new MemoryStream(payload.ToArray(), false), Encoding.UTF8, false);
        }

        private static void RequireSchema(BinaryReader reader)
        {
            if (reader.ReadInt32() != SchemaVersion)
                throw new InvalidDataException("Entity lifecycle descriptor schema is unsupported.");
        }

        private static void RequireEnd(BinaryReader reader)
        {
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException("Entity lifecycle descriptor has trailing bytes.");
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Entity lifecycle descriptor string is required.", nameof(value));
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            if (bytes.Length > MaximumStringBytes)
                throw new ArgumentOutOfRangeException(nameof(value));
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > MaximumStringBytes)
                throw new InvalidDataException("Entity lifecycle descriptor string length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return Encoding.UTF8.GetString(bytes);
        }

        private static void WritePosition(BinaryWriter writer, WorldPosition value)
        {
            writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z);
        }

        private static WorldPosition ReadPosition(BinaryReader reader)
            => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        private static void WriteRotation(BinaryWriter writer, WorldRotation value)
        {
            writer.Write(value.X); writer.Write(value.Y);
            writer.Write(value.Z); writer.Write(value.W);
        }

        private static WorldRotation ReadRotation(BinaryReader reader)
            => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    internal sealed class GenericPrefabEntityLifecycleMaterializer : IEntityMaterializer
    {
        private readonly GenericPrefabMaterializer _materializer;

        internal GenericPrefabEntityLifecycleMaterializer(GenericPrefabMaterializer materializer)
            => _materializer = materializer ?? throw new ArgumentNullException(nameof(materializer));

        public EntityFamily Family => EntityFamily.GenericPrefab;

        public ExpectedBindingDescriptor Materialize(EntityLifecycleCommand command)
        {
            RequireCreate(command);
            GenericPrefabDescriptor descriptor =
                EntityLifecycleDescriptorPayloadCodec.DecodeGenericPrefab(
                    command.DescriptorPayload, command.Identity);
            return _materializer.Materialize(descriptor);
        }

        public void ApplyState(EntityLifecycleCommand command, IResolvedSyncTarget target)
            => throw new InvalidOperationException(
                "Generic prefab state application has no registered native materializer.");

        private static void RequireCreate(EntityLifecycleCommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (command.Operation != EntityLifecycleOperation.Create)
                throw new InvalidOperationException(
                    "Generic prefab materialization only supports Create.");
        }
    }

    internal sealed class ElementResourceEntityLifecycleMaterializer : IEntityMaterializer
    {
        private readonly ElementResourceMaterializer _materializer;

        internal ElementResourceEntityLifecycleMaterializer(ElementResourceMaterializer materializer)
            => _materializer = materializer ?? throw new ArgumentNullException(nameof(materializer));

        public EntityFamily Family => EntityFamily.ElementResource;

        public ExpectedBindingDescriptor Materialize(EntityLifecycleCommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (command.Operation != EntityLifecycleOperation.Create)
                throw new InvalidOperationException(
                    "Element resource materialization only supports Create.");
            ElementResourceDescriptor descriptor =
                EntityLifecycleDescriptorPayloadCodec.DecodeElementResource(
                    command.DescriptorPayload, command.Identity);
            return _materializer.Materialize(descriptor);
        }

        public void ApplyState(EntityLifecycleCommand command, IResolvedSyncTarget target)
            => throw new InvalidOperationException(
                "Element resource state application has no registered native materializer.");
    }

    internal sealed class BuildingEntityLifecycleMaterializer : IEntityMaterializer
    {
        private readonly BuildingMaterializer _materializer;
        private readonly BuildCommitCodec _codec = new();

        internal BuildingEntityLifecycleMaterializer(BuildingMaterializer materializer)
            => _materializer = materializer ?? throw new ArgumentNullException(nameof(materializer));

        public EntityFamily Family => EntityFamily.Building;

        public ExpectedBindingDescriptor Materialize(EntityLifecycleCommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (command.Operation != EntityLifecycleOperation.Create)
                throw new InvalidOperationException(
                    "Building materialization only supports Create.");
            if (!_codec.TryDecode(
                    command.DescriptorPayload,
                    out BuildCommit commit,
                    out string error))
            {
                throw new InvalidDataException(
                    string.IsNullOrWhiteSpace(error)
                        ? "Building lifecycle descriptor is invalid."
                        : error);
            }
            if (!commit.Identity.Equals(command.Identity))
                throw new InvalidDataException(
                    "Building lifecycle descriptor identity does not match the command.");
            return _materializer.Materialize(commit);
        }

        public void ApplyState(EntityLifecycleCommand command, IResolvedSyncTarget target)
            => throw new InvalidOperationException(
                "Building state application has no registered native materializer.");
    }
}
