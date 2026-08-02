using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public enum EntityLifecycleOperation
    {
        Create = 1,
        BindExisting = 2,
        ApplyState = 3,
        Tombstone = 4
    }

    public sealed class EntityLifecycleCommand : ICommandPayload
    {
        public EntityLifecycleOperation Operation { get; }
        public EntityLifecycleIdentity Identity { get; }
        public ImmutablePayload DescriptorPayload { get; }

        public EntityLifecycleCommand(
            EntityLifecycleOperation operation,
            EntityLifecycleIdentity identity,
            ImmutablePayload descriptorPayload)
        {
            if (!Enum.IsDefined(typeof(EntityLifecycleOperation), operation))
                throw new ArgumentOutOfRangeException(nameof(operation));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Operation = operation;
            DescriptorPayload = descriptorPayload == null
                ? throw new ArgumentNullException(nameof(descriptorPayload))
                : new ImmutablePayload(descriptorPayload.ToArray());
        }
    }

    public interface IEntityLifecycleCommandCodec
        : ICommandPayloadCodec<EntityLifecycleCommand> { }
}
