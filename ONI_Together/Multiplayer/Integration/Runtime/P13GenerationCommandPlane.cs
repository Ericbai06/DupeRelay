using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class P13GenerationCommandPlaneBindings
    {
        internal P13SessionAdmissionPorts HostAdmissionPorts { get; }
        internal P13GenerationSessionFactories SessionFactories { get; }
        internal IP13GenerationNativeStepPlanPort NativeStepPlans { get; }

        internal P13GenerationCommandPlaneBindings(
            P13SessionAdmissionPorts hostAdmissionPorts,
            P13GenerationSessionFactories sessionFactories,
            IP13GenerationNativeStepPlanPort nativeStepPlans)
        {
            HostAdmissionPorts = hostAdmissionPorts
                ?? throw new ArgumentNullException(nameof(hostAdmissionPorts));
            SessionFactories = sessionFactories
                ?? throw new ArgumentNullException(nameof(sessionFactories));
            NativeStepPlans = nativeStepPlans
                ?? throw new ArgumentNullException(nameof(nativeStepPlans));
        }
    }

    internal sealed class P13GenerationCommandPlaneParts
    {
        internal HostAuthorityGenerationReservation HostReservation { get; }
        internal ProductionAuthorityRuntimePorts Authority { get; }
        internal P13GenerationCommandPlaneBindings Bindings { get; }

        internal P13GenerationCommandPlaneParts(
            HostAuthorityGenerationReservation hostReservation,
            ProductionAuthorityRuntimePorts authority,
            P13GenerationCommandPlaneBindings bindings)
        {
            HostReservation = hostReservation
                ?? throw new ArgumentNullException(nameof(hostReservation));
            Authority = authority
                ?? throw new ArgumentNullException(nameof(authority));
            Bindings = bindings
                ?? throw new ArgumentNullException(nameof(bindings));
        }
    }

    internal sealed class P13GenerationCommandPlane
    {
        private readonly object _gate = new object();
        private readonly P13AuthenticatedControlBootstrap _bootstrap;
        private readonly HostAuthorityGenerationReservation _hostReservation;
        private bool _finalized;
        private bool _released;

        internal CanonicalEpochGeneration CanonicalGeneration { get; }
        internal ProductionAuthorityRuntimePorts Authority { get; }
        internal P13SessionAdmissionPorts HostAdmissionPorts { get; }
        internal P13GenerationSessionFactories SessionFactories { get; }
        internal IP13GenerationNativeStepPlanPort NativeStepPlans { get; }

        internal P13GenerationCommandPlane(
            CanonicalEpochGeneration generation,
            P13AuthenticatedControlBootstrap bootstrap,
            P13GenerationCommandPlaneParts parts)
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

        internal void FinalizeControl(P13AuthenticatedControlBootstrap bootstrap)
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
