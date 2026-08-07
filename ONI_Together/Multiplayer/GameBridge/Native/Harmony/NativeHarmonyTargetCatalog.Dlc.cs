using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        partial void RegisterDlcTargets()
        {
            Register("dlc.bionic.assign", Signature<BionicUpgradeComponent>(
                nameof(BionicUpgradeComponent.Assign),
                typeof(void), false, typeof(IAssignableIdentity)));
            Register("dlc.bionic.unassign", Signature<BionicUpgradeComponent>(
                nameof(BionicUpgradeComponent.Unassign), typeof(void), false));
            RegisterButton<MinnowImperativePOIStates.Instance>("dlc.minnow.action");
            RegisterButton<FossilBits>("dlc.fossil-bits.action");
            Register("dlc.fossil-minor.action", Signature<MinorFossilDigSite.Instance>(
                "OnExcavateButtonPressed", typeof(void), false));
            Register("dlc.fossil-major.action", Signature<MajorFossilDigSite.Instance>(
                "OnExcavateButtonPressed", typeof(void), false));
            RegisterButton<Studyable>("dlc.studyable.action");
            RegisterDirection<HighEnergyParticleSpawner>("dlc.particle-spawner.direction");
            RegisterDirection<ManualHighEnergyParticleSpawner>("dlc.manual-particle.direction");
            RegisterDirection<HighEnergyParticleRedirector>("dlc.particle-redirector.direction");
            RegisterButton<SetLocker>("dlc.set-locker.action");
            RegisterButton<POITechItemUnlocks.Instance>("dlc.poi-tech.action");
            Register("dlc.poi-tech.acknowledge", Signature<POITechItemUnlocks>(
                "OnNotificationAknowledged", typeof(void), true, typeof(object)));
            RegisterButton<CryoTank>("dlc.cryo-tank.action");
            Register("dlc.temporal-tear.fire", Signature<TemporalTearOpener.Instance>(
                nameof(TemporalTearOpener.Instance.FireTemporalTearOpener),
                typeof(void), false, typeof(TemporalTearOpener.Instance)));
            Register("dlc.cluster-filter.location", Signature<LogicClusterLocationSensor>(
                nameof(LogicClusterLocationSensor.SetLocationEnabled),
                typeof(void), false, typeof(AxialI), typeof(bool)));
            Register("dlc.cluster-filter.space", Signature<LogicClusterLocationSensor>(
                nameof(LogicClusterLocationSensor.SetSpaceEnabled),
                typeof(void), false, typeof(bool)));
            Register("dlc.remote-dock.future", Signature<RemoteWorkTerminal>(
                "set_FutureDock", typeof(void), false, typeof(RemoteWorkerDock))
                .AsPropertySetter());
            Register("dlc.rocket.destination", Signature<RocketClusterDestinationSelector>(
                nameof(RocketClusterDestinationSelector.SetDestination),
                typeof(void), false, typeof(AxialI)));
            Register("dlc.rocket.destination-pad", Signature<RocketClusterDestinationSelector>(
                nameof(RocketClusterDestinationSelector.SetDestinationPad),
                typeof(void), false, typeof(LaunchPad)));
            Register("dlc.rocket.repeat", Signature<RocketClusterDestinationSelector>(
                "set_Repeat", typeof(void), false, typeof(bool))
                .AsPropertySetter());
            Register("dlc.rocket.return-trip", Signature<RocketClusterDestinationSelector>(
                nameof(RocketClusterDestinationSelector.SetUpReturnTrip),
                typeof(void), false));
            Register("dlc.rocket.restrict-grounded", Signature<RocketControlStation>(
                "set_RestrictWhenGrounded", typeof(void), false, typeof(bool))
                .AsPropertySetter());
            Register("dlc.geothermal.action", Signature<GeothermalController.StatesInstance>(
                "ISidescreenButtonControl.OnSidescreenButtonPressed",
                typeof(void), false));
        }

        private void RegisterButton<TTarget>(string targetId)
            => Register(targetId, Signature<TTarget>(
                "OnSidescreenButtonPressed", typeof(void), false));

        private void RegisterDirection<TTarget>(string targetId)
            => Register(targetId, Signature<TTarget>(
                "set_Direction", typeof(void), false, typeof(EightDirection))
                .AsPropertySetter());
    }
}
