using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class DlcHarmonyIngressBindings
    {
        private readonly IReadOnlyDictionary<string, HarmonyIngressBinding> _bindings;

        public HarmonyIngressBinding MinnowAction => Require("dlc.minnow.action");
        public HarmonyIngressBinding BionicAssign => Require("dlc.bionic.assign");
        public HarmonyIngressBinding BionicUnassign => Require("dlc.bionic.unassign");
        public HarmonyIngressBinding FossilBitsAction => Require("dlc.fossil-bits.action");
        public HarmonyIngressBinding FossilMinorAction => Require("dlc.fossil-minor.action");
        public HarmonyIngressBinding FossilMajorAction => Require("dlc.fossil-major.action");
        public HarmonyIngressBinding StudyableAction => Require("dlc.studyable.action");
        public HarmonyIngressBinding ParticleSpawnerDirection => Require("dlc.particle-spawner.direction");
        public HarmonyIngressBinding ManualParticleDirection => Require("dlc.manual-particle.direction");
        public HarmonyIngressBinding ParticleRedirectorDirection => Require("dlc.particle-redirector.direction");
        public HarmonyIngressBinding SetLockerAction => Require("dlc.set-locker.action");
        public HarmonyIngressBinding PoiTechAction => Require("dlc.poi-tech.action");
        public HarmonyIngressBinding PoiTechAcknowledge => Require("dlc.poi-tech.acknowledge");
        public HarmonyIngressBinding CryoTankAction => Require("dlc.cryo-tank.action");
        public HarmonyIngressBinding TemporalTearFire => Require("dlc.temporal-tear.fire");
        public HarmonyIngressBinding ClusterFilterLocation => Require("dlc.cluster-filter.location");
        public HarmonyIngressBinding ClusterFilterSpace => Require("dlc.cluster-filter.space");
        public HarmonyIngressBinding RemoteDockFuture => Require("dlc.remote-dock.future");
        public HarmonyIngressBinding RocketDestination => Require("dlc.rocket.destination");
        public HarmonyIngressBinding RocketDestinationPad => Require("dlc.rocket.destination-pad");
        public HarmonyIngressBinding RocketRepeat => Require("dlc.rocket.repeat");
        public HarmonyIngressBinding RocketReturnTrip => Require("dlc.rocket.return-trip");
        public HarmonyIngressBinding RocketRestrictGrounded => Require("dlc.rocket.restrict-grounded");
        public HarmonyIngressBinding GeothermalAction => Require("dlc.geothermal.action");

        public DlcHarmonyIngressBindings(IEnumerable<HarmonyIngressBinding> bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            var indexed = new Dictionary<string, HarmonyIngressBinding>(StringComparer.Ordinal);
            foreach (HarmonyIngressBinding binding in bindings)
            {
                if (binding == null || !indexed.TryAdd(binding.TargetId, binding))
                    throw new InvalidOperationException("DLC Harmony ingress bindings must be unique.");
            }
            _bindings = indexed;
        }

        private HarmonyIngressBinding Require(string targetId)
            => _bindings.TryGetValue(targetId, out HarmonyIngressBinding binding)
                ? binding
                : throw new InvalidOperationException(
                    $"DLC Harmony ingress '{targetId}' is unavailable.");
    }
}
