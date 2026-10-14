using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed partial class AuthenticatedControlBootstrap
    {
        private ProductionSessionControl _activeControl;
        private ProductionSessionControl _releasedControl;
        private CanonicalEpochGeneration? _releasedGeneration;

        internal void PrepareGeneration(
            CanonicalGenerationInputs inputs,
            IGenerationNativeStepPlanPort nativeStepPlans)
        {
            ValidateGenerationInputs(inputs, nativeStepPlans);
            lock (_gate)
            {
                if (_state != AuthenticatedControlBootstrapState.Prepared
                    || _generation.HasValue || _nativeStepPlans != null)
                {
                    throw new InvalidOperationException(
                        "The  bootstrap cannot prepare another generation.");
                }
                HostAdmissions.PrepareGeneration(inputs.CanonicalGeneration);
                _generation = inputs.CanonicalGeneration;
                _nativeStepPlans = nativeStepPlans;
                _state = AuthenticatedControlBootstrapState.GenerationPrepared;
            }
        }

        internal void CompleteGenerationActivation(
            CanonicalGenerationInputs inputs,
            IGenerationNativeStepPlanPort nativeStepPlans,
            ProductionSessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            ValidateGenerationInputs(inputs, nativeStepPlans);
            lock (_gate)
            {
                if (_state != AuthenticatedControlBootstrapState.GenerationPrepared
                    || _generation != inputs.CanonicalGeneration
                    || !ReferenceEquals(_nativeStepPlans, nativeStepPlans)
                    || control.CanonicalGeneration != inputs.CanonicalGeneration
                    || _activeControl != null)
                {
                    throw new InvalidOperationException(
                        "The  generation activation is not the exact prepared binding.");
                }
                _activeControl = control;
                _state = AuthenticatedControlBootstrapState.GenerationActive;
                PhysicalGridCorrectionRuntime.Activate(GridCorrection, inputs.CanonicalGeneration);
            }
        }

        internal void ReleaseGeneration(
            CanonicalEpochGeneration generation,
            ProductionSessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (_state == AuthenticatedControlBootstrapState.Terminal
                    && _releasedGeneration == generation
                    && ReferenceEquals(_releasedControl, control))
                {
                    return;
                }
                if (_state != AuthenticatedControlBootstrapState.GenerationActive
                    || _generation != generation
                    || !ReferenceEquals(_activeControl, control))
                {
                    throw new InvalidOperationException(
                        "Only the exact active  bootstrap generation may release.");
                }
                HostAdmissions.ReleaseGeneration(generation);
                _releasedControl = control;
                _releasedGeneration = generation;
                _activeControl = null;
                _nativeStepPlans = null;
                _generation = null;
                _state = AuthenticatedControlBootstrapState.Terminal;
            }
            GridCorrection.RetireGeneration();
            ClientActivation.Terminate();
            ClientProjections.Terminate();
            if (TransportLifecycle.TryStop() == TransportStopResult.Faulted)
            {
                throw new InvalidOperationException(
                    "The  bootstrap native lifecycle failed while stopping.");
            }
        }

        internal void AbortPreparedGeneration(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_state != AuthenticatedControlBootstrapState.GenerationPrepared
                    || _generation != generation || _activeControl != null)
                {
                    throw new InvalidOperationException(
                        "Only the exact prepared  generation may abort.");
                }
                HostAdmissions.ReleaseGeneration(generation);
                _nativeStepPlans = null;
                _generation = null;
                _state = AuthenticatedControlBootstrapState.Terminal;
            }
            GridCorrection.RetireGeneration();
            ClientActivation.Terminate();
            ClientProjections.Terminate();
            TransportLifecycle.TryStop();
        }

        private void ValidateGenerationInputs(
            CanonicalGenerationInputs inputs,
            IGenerationNativeStepPlanPort nativeStepPlans)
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
