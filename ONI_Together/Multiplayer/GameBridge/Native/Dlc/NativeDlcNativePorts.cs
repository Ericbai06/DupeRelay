using System;
using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Dlc;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Dlc
{
    public sealed class NativeDlcNativePorts : IDlcNativePorts
    {
        private readonly NativeTargetHandlePort _targets;
        private readonly IHarmonyExecutionPermitIssuer _permits;
        private readonly DlcHarmonyIngressBindings _ingress;
        public NativeDlcNativePorts(
            NativeTargetHandlePort targets,
            IHarmonyExecutionPermitIssuer permits,
            DlcHarmonyIngressBindings ingress)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _permits = permits ?? throw new ArgumentNullException(nameof(permits));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        }

        public void Apply(BionicAssignmentCommit commit, ResolvedEntityTarget upgradeTarget,
            ResolvedEntityTarget expectedTarget, ResolvedEntityTarget desiredTarget)
        {
            BionicUpgradeComponent upgrade = Require<BionicUpgradeComponent>(upgradeTarget);
            IAssignableIdentity expected = ResolveAssignee(expectedTarget);
            IAssignableIdentity desired = ResolveAssignee(desiredTarget);
            bool matches = expected == null ? !upgrade.IsAssigned() : upgrade.IsAssignedTo(expected);
            if (!matches) throw new InvalidOperationException("Native bionic assignee differs from the commit precondition.");
            if (desired == null) Run(_ingress.BionicUnassign, upgrade.Unassign);
            else if (upgrade.CanAssignTo(desired))
                Run(_ingress.BionicAssign, () => upgrade.Assign(desired));
            else throw new InvalidOperationException("Native bionic upgrade rejects the planned assignee.");
        }

        public void Apply(RemoteWorkerDockCommit commit, ResolvedEntityTarget terminalTarget,
            ResolvedEntityTarget expectedTarget, ResolvedEntityTarget desiredTarget)
        {
            RemoteWorkTerminal terminal = Require<RemoteWorkTerminal>(terminalTarget);
            RemoteWorkerDock expected = Optional<RemoteWorkerDock>(expectedTarget);
            RemoteWorkerDock desired = Optional<RemoteWorkerDock>(desiredTarget);
            if (terminal.FutureDock != expected)
                throw new InvalidOperationException("Native dock differs from the commit precondition.");
            if (desired != null && desired.GetMyWorldId() != terminal.GetMyWorldId())
                throw new InvalidOperationException("Native remote worker dock belongs to another world.");
            Run(_ingress.RemoteDockFuture, () => terminal.FutureDock = desired);
        }

        public void Apply(PoiTechCommit commit, ResolvedEntityTarget target)
        {
            POITechItemUnlocks.Instance smi = RequireObject(target)
                .GetSMI<POITechItemUnlocks.Instance>()
                ?? throw new InvalidOperationException("Native POI tech state machine is unavailable.");
            if (commit.Kind == PoiTechMutationKind.SetPendingChore)
            {
                Require(smi.sm.pendingChore.Get(smi), commit.State.Expected, "POI pending chore");
                var traverse = Traverse.Create(smi);
                Chore chore = traverse.Field("unlockChore").GetValue<Chore>();
                smi.sm.pendingChore.Set(commit.State.Desired, smi);
                if (commit.State.Desired && chore == null) traverse.Method("CreateChore").GetValue();
                else if (!commit.State.Desired && chore != null) traverse.Method("CancelChore").GetValue();
                return;
            }
            Require(smi.sm.seenNotification.Get(smi), commit.State.Expected, "POI notification");
            smi.sm.seenNotification.Set(commit.State.Desired, smi);
        }

        public void Apply(GeothermalControllerCommit commit, ResolvedEntityTarget target)
        {
            GeothermalController controller = Require<GeothermalController>(target);
            int expected = checked((int)commit.ExpectedProgress);
            int desired = checked((int)commit.DesiredProgress);
            if (!commit.ExpectedProgress.Equals((float)expected)
                || !commit.DesiredProgress.Equals((float)desired)
                || (int)controller.State != expected)
                throw new InvalidOperationException("Native geothermal progress differs from the commit precondition.");
            GeothermalController.StatesInstance smi = controller.smi
                ?? throw new InvalidOperationException("Native geothermal state machine is unavailable.");
            Run(_ingress.GeothermalAction, () =>
                Traverse.Create(smi).Method(
                    "ISidescreenButtonControl.OnSidescreenButtonPressed").GetValue());
            if ((int)controller.State != desired)
                throw new InvalidOperationException("Native geothermal transition did not reach the committed state.");
        }

        public void Apply(FossilMarkerCommit commit, ResolvedEntityTarget target)
        {
            GameObject gameObject = RequireObject(target);
            switch (commit.Kind)
            {
                case FossilMarkerKind.FossilBits:
                    FossilBits bits = gameObject.GetComponent<FossilBits>()
                        ?? throw new InvalidOperationException("Native fossil bits are unavailable.");
                    Require(bits.MarkedForDig, commit.Marked.Expected, "fossil marker");
                    Run(_ingress.FossilBitsAction, bits.OnSidescreenButtonPressed);
                    return;
                case FossilMarkerKind.MinorFossilDigSite:
                    ApplyMinor(commit, gameObject);
                    return;
                case FossilMarkerKind.MajorFossilDigSite:
                    ApplyMajor(commit, gameObject);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(commit.Kind));
            }
        }

        public void Activate(CryoTankActivationCommit commit, ResolvedEntityTarget target)
        {
            CryoTank tank = Require<CryoTank>(target);
            if (tank.HasDefrostedFriend())
                throw new InvalidOperationException("Native cryo tank was already activated.");
            tank.ActivateChore();
        }

        public void Apply(ParticleDirectionCommit commit, ResolvedEntityTarget target)
        {
            GameObject gameObject = RequireObject(target);
            IHighEnergyParticleDirection particle =
                gameObject.GetComponent<HighEnergyParticleSpawner>()
                ?? (IHighEnergyParticleDirection)gameObject.GetComponent<ManualHighEnergyParticleSpawner>()
                ?? gameObject.GetComponent<HighEnergyParticleRedirector>()
                ?? throw new InvalidOperationException("Native particle direction target is unavailable.");
            Require((int)particle.Direction, commit.Direction.Expected, "particle direction");
            HarmonyIngressBinding particleIngress = particle switch
            {
                HighEnergyParticleSpawner _ => _ingress.ParticleSpawnerDirection,
                ManualHighEnergyParticleSpawner _ => _ingress.ManualParticleDirection,
                HighEnergyParticleRedirector _ => _ingress.ParticleRedirectorDirection,
                _ => throw new InvalidOperationException("Unsupported Native particle target.")
            };
            Run(particleIngress, () =>
                particle.Direction = (EightDirection)commit.Direction.Desired);
        }

        public void Apply(RocketSettingsCommit commit, ResolvedEntityTarget target,
            ResolvedEntityTarget padTarget)
        {
            GameObject gameObject = RequireObject(target);
            if (commit.Kind == RocketSettingsTargetKind.ControlStation)
            {
                RocketControlStation station = gameObject.GetComponent<RocketControlStation>()
                    ?? throw new InvalidOperationException("Native rocket control station is unavailable.");
                Run(_ingress.RocketRestrictGrounded, () =>
                    station.RestrictWhenGrounded = commit.Settings.RestrictWhenGrounded);
                return;
            }
            RocketModuleCluster module = gameObject.GetComponent<RocketModuleCluster>()
                ?? throw new InvalidOperationException("Native rocket module is unavailable.");
            RocketClusterDestinationSelector selector = module.CraftInterface?.GetClusterDestinationSelector()
                ?? throw new InvalidOperationException("Native destination selector is unavailable.");
            AxialI destination = commit.Settings.HasDestination
                ? new AxialI(commit.Settings.Destination.Q, commit.Settings.Destination.R)
                : AxialI.INVALID;
            Run(_ingress.RocketDestination, () => selector.SetDestination(destination));
            Run(_ingress.RocketRepeat, () => selector.Repeat = commit.Settings.Repeat);
            Run(_ingress.RocketDestinationPad, () =>
                selector.SetDestinationPad(Optional<LaunchPad>(padTarget)));
        }

        public void Apply(ClusterLocationFilterCommit commit, ResolvedEntityTarget target)
        {
            LogicClusterLocationSensor sensor = Require<LogicClusterLocationSensor>(target);
            List<AxialI> current = Traverse.Create(sensor).Field("activeLocations").GetValue<List<AxialI>>()
                ?? throw new InvalidOperationException("Native cluster filter state is unavailable.");
            var desired = new HashSet<AxialI>();
            foreach (AxialCoordinateValue value in commit.Filter.ActiveLocations)
                desired.Add(new AxialI(value.Q, value.R));
            foreach (AxialI location in new List<AxialI>(current))
                if (!desired.Contains(location))
                    Run(_ingress.ClusterFilterLocation, () =>
                        sensor.SetLocationEnabled(location, false));
            foreach (AxialI location in desired)
                if (!current.Contains(location))
                    Run(_ingress.ClusterFilterLocation, () =>
                        sensor.SetLocationEnabled(location, true));
            if (sensor.ActiveInSpace != commit.Filter.ActiveInSpace)
                Run(_ingress.ClusterFilterSpace, () =>
                    sensor.SetSpaceEnabled(commit.Filter.ActiveInSpace));
        }

        public void Apply(SetLockerCommit commit, ResolvedEntityTarget target)
        {
            SetLocker locker = Require<SetLocker>(target);
            var traverse = Traverse.Create(locker);
            Require(traverse.Field("pendingRummage").GetValue<bool>(), commit.Pending.Expected, "locker pending");
            Chore chore = traverse.Field("chore").GetValue<Chore>();
            if (commit.Pending.Desired && chore == null) locker.ActivateChore();
            else if (!commit.Pending.Desired && chore != null) locker.CancelChore();
            traverse.Field("pendingRummage").SetValue(commit.Pending.Desired);
        }

        public void Apply(StudyableCommit commit, ResolvedEntityTarget target)
        {
            Studyable studyable = Require<Studyable>(target);
            var marked = Traverse.Create(studyable).Field("markedForStudy");
            Require(marked.GetValue<bool>(), commit.Marked.Expected, "studyable marker");
            marked.SetValue(commit.Marked.Desired);
            studyable.Refresh();
        }

        public void Open(TemporalTearCommit commit, ResolvedEntityTarget target)
        {
            TemporalTearOpener.Instance opener = RequireObject(target).GetSMI<TemporalTearOpener.Instance>()
                ?? throw new InvalidOperationException("Native temporal tear opener is unavailable.");
            Run(_ingress.TemporalTearFire, () =>
                Traverse.Create(opener).Method("FireTemporalTearOpener", opener).GetValue());
        }

        public void Apply(MinnowDeliveryCommit commit, ResolvedEntityTarget target)
        {
            MinnowImperativePOIStates.Instance smi = RequireMinnow(target);
            Require(smi.sm.hasClickedSideScreen.Get(smi), commit.DeliveryEnabled.Expected, "minnow delivery");
            smi.sm.hasClickedSideScreen.Set(commit.DeliveryEnabled.Desired, smi);
        }

        public void Apply(MinnowDiscoverCommit commit, ResolvedEntityTarget target)
        {
            MinnowImperativePOIStates.Instance smi = RequireMinnow(target);
            Require(smi.sm.hasShownQuestPopup.Get(smi), commit.QuestDiscovered.Expected, "minnow discovery");
            smi.sm.hasShownQuestPopup.Set(commit.QuestDiscovered.Desired, smi);
        }

        private void ApplyMinor(FossilMarkerCommit commit, GameObject target)
        {
            MinorFossilDigSite.Instance fossil = target.GetSMI<MinorFossilDigSite.Instance>()
                ?? throw new InvalidOperationException("Native minor fossil site is unavailable.");
            Require(fossil.sm.MarkedForDig.Get(fossil), commit.Marked.Expected, "minor fossil marker");
            Run(_ingress.FossilMinorAction, fossil.OnExcavateButtonPressed);
        }

        private void ApplyMajor(FossilMarkerCommit commit, GameObject target)
        {
            MajorFossilDigSite.Instance fossil = target.GetSMI<MajorFossilDigSite.Instance>()
                ?? throw new InvalidOperationException("Native major fossil site is unavailable.");
            Require(fossil.sm.MarkedForDig.Get(fossil), commit.Marked.Expected, "major fossil marker");
            Run(_ingress.FossilMajorAction, fossil.OnExcavateButtonPressed);
        }

        private IAssignableIdentity ResolveAssignee(ResolvedEntityTarget target)
        {
            if (target == null) return null;
            GameObject gameObject = RequireObject(target);
            MinionIdentity minion = gameObject.GetComponent<MinionIdentity>();
            if (minion != null)
                return minion.GetSoleOwner()?.GetComponent<MinionAssignablesProxy>() ?? (IAssignableIdentity)minion;
            return gameObject.GetComponent<StoredMinionIdentity>()
                ?? throw new InvalidOperationException("Native bionic assignee is unavailable.");
        }

        private MinnowImperativePOIStates.Instance RequireMinnow(ResolvedEntityTarget target)
            => RequireObject(target).GetSMI<MinnowImperativePOIStates.Instance>()
                ?? throw new InvalidOperationException("Native minnow state machine is unavailable.");

        private T Require<T>(ResolvedEntityTarget target) where T : Component
            => RequireObject(target).GetComponent<T>()
                ?? throw new InvalidOperationException("Native target component is unavailable: " + typeof(T).Name);

        private T Optional<T>(ResolvedEntityTarget target) where T : Component
            => target == null ? null : Require<T>(target);

        private GameObject RequireObject(ResolvedEntityTarget target) => _targets.Require(target);

        private void Run(HarmonyIngressBinding ingress, System.Action action)
        {
            using IDisposable permit = _permits.PermitExecution(ingress);
            action();
        }

        private static void Require<T>(T actual, T expected, string label)
        {
            if (!Equals(actual, expected))
                throw new InvalidOperationException("Native " + label + "differs from the commit precondition.");
        }
    }
}
