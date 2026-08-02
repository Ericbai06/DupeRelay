using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public interface IDlcNativePorts :
        IBionicAssignmentNativePort,
        IRemoteWorkerDockNativePort,
        IPoiTechNativePort,
        IGeothermalNativePort,
        IFossilMarkerNativePort,
        ICryoTankNativePort,
        IParticleDirectionNativePort,
        IRocketSettingsNativePort,
        IClusterLocationFilterNativePort,
        ISetLockerNativePort,
        IStudyableNativePort,
        ITemporalTearNativePort,
        IMinnowDeliveryNativePort,
        IMinnowDiscoverNativePort
    {
    }

    public interface IDlcTargetPort
    {
        bool TryResolve(
            SyncTargetId target,
            out ResolvedEntityTarget resolved,
            out TargetResolutionFailure failure);
    }

    public interface IBionicAssignmentNativePort
    {
        void Apply(
            BionicAssignmentCommit commit,
            ResolvedEntityTarget upgrade,
            ResolvedEntityTarget expectedAssignee,
            ResolvedEntityTarget desiredAssignee);
    }

    public interface IRemoteWorkerDockNativePort
    {
        void Apply(
            RemoteWorkerDockCommit commit,
            ResolvedEntityTarget terminal,
            ResolvedEntityTarget expectedDock,
            ResolvedEntityTarget desiredDock);
    }

    public interface IPoiTechNativePort
    {
        void Apply(PoiTechCommit commit, ResolvedEntityTarget target);
    }

    public interface IGeothermalNativePort
    {
        void Apply(GeothermalControllerCommit commit, ResolvedEntityTarget target);
    }

    public interface IFossilMarkerNativePort
    {
        void Apply(FossilMarkerCommit commit, ResolvedEntityTarget target);
    }

    public interface ICryoTankNativePort
    {
        void Activate(CryoTankActivationCommit commit, ResolvedEntityTarget target);
    }

    public interface IParticleDirectionNativePort
    {
        void Apply(ParticleDirectionCommit commit, ResolvedEntityTarget target);
    }

    public interface IRocketSettingsNativePort
    {
        void Apply(
            RocketSettingsCommit commit,
            ResolvedEntityTarget target,
            ResolvedEntityTarget pad);
    }

    public interface IClusterLocationFilterNativePort
    {
        void Apply(ClusterLocationFilterCommit commit, ResolvedEntityTarget target);
    }

    public interface ISetLockerNativePort
    {
        void Apply(SetLockerCommit commit, ResolvedEntityTarget target);
    }

    public interface IStudyableNativePort
    {
        void Apply(StudyableCommit commit, ResolvedEntityTarget target);
    }

    public interface ITemporalTearNativePort
    {
        void Open(TemporalTearCommit commit, ResolvedEntityTarget target);
    }

    public interface IMinnowDeliveryNativePort
    {
        void Apply(MinnowDeliveryCommit commit, ResolvedEntityTarget target);
    }

    public interface IMinnowDiscoverNativePort
    {
        void Apply(MinnowDiscoverCommit commit, ResolvedEntityTarget target);
    }
}
