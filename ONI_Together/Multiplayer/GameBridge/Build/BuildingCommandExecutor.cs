using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Build
{
    public sealed class BuildingCommandExecutor
        : ITypedCommandExecutor<BuildCommit, PlannedCreationTarget>
    {
        private readonly BuildingMaterializer _materializer;

        public BuildingCommandExecutor(BuildingMaterializer materializer)
        {
            _materializer = materializer
                ?? throw new ArgumentNullException(nameof(materializer));
        }

        public CommandExecutionResult Execute(
            BuildCommit payload,
            PlannedCreationTarget resolvedTarget,
            CommandExecutionContext context)
        {
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (resolvedTarget == null)
                throw new ArgumentNullException(nameof(resolvedTarget));
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (!resolvedTarget.Identity.Equals(payload.Identity))
                return CommandExecutionResult.Failure(
                    "Resolved build identity conflicts with command payload.");
            _materializer.Materialize(payload);
            return CommandExecutionResult.Success;
        }
    }
}
