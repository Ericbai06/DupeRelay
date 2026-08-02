using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed partial class P13AuthenticatedControlBootstrap
    {
        private ProductionP13SessionControl _activeControl;
        private ProductionP13SessionControl _releasedControl;
        private CanonicalEpochGeneration? _releasedGeneration;

        internal void PrepareGeneration(
            P13CanonicalGenerationInputs inputs,
            IP13GenerationNativeStepPlanPort nativeStepPlans)
        {
            ValidateGenerationInputs(inputs, nativeStepPlans);
            lock (_gate)
            {
                if (_state != P13AuthenticatedControlBootstrapState.Prepared
                    || _generation.HasValue || _nativeStepPlans != null)
                {
                    throw new InvalidOperationException(
                        "The P13 bootstrap cannot prepare another generation.");
                }
                HostAdmissions.PrepareGeneration(inputs.CanonicalGeneration);
                _generation = inputs.CanonicalGeneration;
                _nativeStepPlans = nativeStepPlans;
                _state = P13AuthenticatedControlBootstrapState.GenerationPrepared;
            }
        }

        internal void CompleteGenerationActivation(
            P13CanonicalGenerationInputs inputs,
            IP13GenerationNativeStepPlanPort nativeStepPlans,
            ProductionP13SessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            ValidateGenerationInputs(inputs, nativeStepPlans);
            lock (_gate)
            {
                if (_state != P13AuthenticatedControlBootstrapState.GenerationPrepared
                    || _generation != inputs.CanonicalGeneration
                    || !ReferenceEquals(_nativeStepPlans, nativeStepPlans)
                    || control.CanonicalGeneration != inputs.CanonicalGeneration
                    || _activeControl != null)
                {
                    throw new InvalidOperationException(
                        "The P13 generation activation is not the exact prepared binding.");
                }
                _activeControl = control;
                _state = P13AuthenticatedControlBootstrapState.GenerationActive;
            }
        }

        internal void ReleaseGeneration(
            CanonicalEpochGeneration generation,
            ProductionP13SessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (_state == P13AuthenticatedControlBootstrapState.Terminal
                    && _releasedGeneration == generation
                    && ReferenceEquals(_releasedControl, control))
                {
                    return;
                }
                if (_state != P13AuthenticatedControlBootstrapState.GenerationActive
                    || _generation != generation
                    || !ReferenceEquals(_activeControl, control))
                {
                    throw new InvalidOperationException(
                        "Only the exact active P13 bootstrap generation may release.");
                }
                HostAdmissions.ReleaseGeneration(generation);
                _releasedControl = control;
                _releasedGeneration = generation;
                _activeControl = null;
                _nativeStepPlans = null;
                _generation = null;
                _state = P13AuthenticatedControlBootstrapState.Terminal;
            }
            ClientActivation.Terminate();
            ClientProjections.Terminate();
            if (TransportLifecycle.TryStop() == P13TransportStopResult.Faulted)
            {
                throw new InvalidOperationException(
                    "The P13 bootstrap native lifecycle failed while stopping.");
            }
        }

        internal void AbortPreparedGeneration(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_state != P13AuthenticatedControlBootstrapState.GenerationPrepared
                    || _generation != generation || _activeControl != null)
                {
                    throw new InvalidOperationException(
                        "Only the exact prepared P13 generation may abort.");
                }
                HostAdmissions.ReleaseGeneration(generation);
                _nativeStepPlans = null;
                _generation = null;
                _state = P13AuthenticatedControlBootstrapState.Terminal;
            }
            ClientActivation.Terminate();
            ClientProjections.Terminate();
            TransportLifecycle.TryStop();
        }

        private void ValidateGenerationInputs(
            P13CanonicalGenerationInputs inputs,
            IP13GenerationNativeStepPlanPort nativeStepPlans)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (nativeStepPlans == null)
                throw new ArgumentNullException(nameof(nativeStepPlans));
            if (!ReferenceEquals(inputs.WireIngress, _inputs.WireIngress)
                || !ReferenceEquals(
                    inputs.ClientCapacities, _inputs.ClientCapacities))
            {
                throw new ArgumentException(
                    "Generation inputs do not belong to this authenticated bootstrap.",
                    nameof(inputs));
            }
        }
    }
}
