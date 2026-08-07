using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class GenerationCommandPlaneBindings
    {
        internal SessionAdmissionPorts HostAdmissionPorts { get; }
        internal GenerationSessionFactories SessionFactories { get; }
        internal IGenerationNativeStepPlanPort NativeStepPlans { get; }

        internal GenerationCommandPlaneBindings(
            SessionAdmissionPorts hostAdmissionPorts,
            GenerationSessionFactories sessionFactories,
            IGenerationNativeStepPlanPort nativeStepPlans)
        {
            HostAdmissionPorts = hostAdmissionPorts
                ?? throw new ArgumentNullException(nameof(hostAdmissionPorts));
            SessionFactories = sessionFactories
                ?? throw new ArgumentNullException(nameof(sessionFactories));
            NativeStepPlans = nativeStepPlans
                ?? throw new ArgumentNullException(nameof(nativeStepPlans));
        }
    }

    internal sealed class GenerationCommandPlaneParts
    {
        internal HostAuthorityGenerationReservation HostReservation { get; }
        internal ProductionAuthorityRuntimePorts Authority { get; }
        internal GenerationCommandPlaneBindings Bindings { get; }

        internal GenerationCommandPlaneParts(
            HostAuthorityGenerationReservation hostReservation,
            ProductionAuthorityRuntimePorts authority,
            GenerationCommandPlaneBindings bindings)
        {
            HostReservation = hostReservation
                ?? throw new ArgumentNullException(nameof(hostReservation));
            Authority = authority
                ?? throw new ArgumentNullException(nameof(authority));
            Bindings = bindings
                ?? throw new ArgumentNullException(nameof(bindings));
        }
    }

    internal sealed class GenerationCommandPlane
    {
        private readonly object _gate = new object();
        private readonly AuthenticatedControlBootstrap _bootstrap;
        private readonly HostAuthorityGenerationReservation _hostReservation;
        private bool _finalized;
        private bool _released;

        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal ProductionAuthorityRuntimePorts Authority { get; }
        internal SessionAdmissionPorts HostAdmissionPorts { get; }
        internal GenerationSessionFactories SessionFactories { get; }
        internal IGenerationNativeStepPlanPort NativeStepPlans { get; }

        internal GenerationCommandPlane(
            CanonicalEpochGeneration generation,
            AuthenticatedControlBootstrap bootstrap,
            GenerationCommandPlaneParts parts)
        {
            CanonicalGeneration = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            _bootstrap = bootstrap
                ?? throw new ArgumentNullException(nameof(bootstrap));
            if (parts == null) throw new ArgumentNullException(nameof(parts));
            _hostReservation = parts.HostReservation;
            Authority = parts.Authority;
            HostAdmissionPorts = parts.Bindings.HostAdmissionPorts;
            SessionFactories = parts.Bindings.SessionFactories;
            NativeStepPlans = parts.Bindings.NativeStepPlans;
            if (SessionFactories.CanonicalGeneration != CanonicalGeneration)
            {
                throw new ArgumentException(
                    "Command-plane session factories target another generation.",
                    nameof(parts));
            }
        }

        internal void FinalizeControl(AuthenticatedControlBootstrap bootstrap)
        {
            lock (_gate)
            {
                if (_released || _finalized
                    || !ReferenceEquals(_bootstrap, bootstrap)
                    || bootstrap.CanonicalGeneration != CanonicalGeneration)
                {
                    throw new InvalidOperationException(
                        "Only the exact live bootstrap may finalize this command plane.");
                }
                if (_hostReservation.CanonicalGeneration != CanonicalGeneration
                    || !ReferenceEquals(
                        _hostReservation.Admissions,
                        bootstrap.HostAdmissions))
                {
                    throw new InvalidOperationException(
                        "Host authority reservation does not match the command plane.");
                }
                _hostReservation.Commit();
                _finalized = true;
            }
        }

        internal void ReleaseUnpublished()
        {
            lock (_gate)
            {
                if (_released) return;
                try
                {
                    _hostReservation.ReleaseUnpublished();
                }
                finally
                {
                    Authority.TeardownUnpublishedGeneration();
                    _released = true;
                }
            }
        }
    }
}
