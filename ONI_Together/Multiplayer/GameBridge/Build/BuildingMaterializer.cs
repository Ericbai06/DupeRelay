using System;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Build
{
    public interface IBuildingNativeAdapter
    {
        ExpectedBindingDescriptor Materialize(
            BuildCommit commit,
            INativeMaterializationObservation observation);
    }

    public interface IUtilityBuildingNativeAdapter : IBuildingNativeAdapter
    {
        ExpectedBindingDescriptor ApplyUtilityConnections(BuildCommit commit);
    }

    public sealed class BuildingMaterializer
    {
        private readonly IBuildingNativeAdapter _nativeAdapter;
        private readonly EntityCreationMaterialization _creation;
        private readonly NativeMutationGate _mutationGate;

        public BuildingMaterializer(
            IBuildingNativeAdapter nativeAdapter,
            EntityCreationMaterialization creation,
            NativeMutationGate mutationGate)
        {
            _nativeAdapter = nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter));
            _creation = creation ?? throw new ArgumentNullException(nameof(creation));
            _mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public ExpectedBindingDescriptor Materialize(BuildCommit commit)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            _mutationGate.Require(
                NativeMutationAdmission.CommandExecution,
                $"build:{commit.Kind}");
            if (_mutationGate.Current is not ExecutionMutationContext execution
                || !execution.CommandContext.Command.Target.Equals(
                    commit.Identity.ToTarget(
                        ONI_Together.Multiplayer.Common.Protocol.CommandScope.Building)))
                throw new InvalidOperationException(
                    "Build commit identity does not match the active command target.");
            if (!commit.ExpectedBinding.Matches(commit.Identity))
                throw new InvalidOperationException(
                    "Build commit binding descriptor conflicts with its planned identity.");

            if (commit.ExistingUtility)
                return (_nativeAdapter as IUtilityBuildingNativeAdapter
                    ?? throw new InvalidOperationException("The native adapter cannot reconnect existing utilities."))
                    .ApplyUtilityConnections(commit);

            return _creation.Execute(
                commit.Identity,
                commit.ExpectedBinding,
                observation => _nativeAdapter.Materialize(commit, observation));
        }
    }
}
