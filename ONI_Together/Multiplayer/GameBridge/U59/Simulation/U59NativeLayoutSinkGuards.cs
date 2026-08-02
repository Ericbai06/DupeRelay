using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    public sealed class U59NativeLayoutSinkGuards
    {
        private readonly U59NativeLayoutProducerTargetCatalog _catalog;

        public U59NativeLayoutSinkGuards(U59NativeLayoutProducerTargetCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public U59NativeLayoutRegistration Validate(
            U59NativeLayoutProducerContext context,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (!context.IsSimulationRate)
                throw new InvalidOperationException(
                    "Render and unknown-rate U59 bucket registrations are closed.");
            if (groupIndex < 0) throw new ArgumentOutOfRangeException(nameof(groupIndex));
            if (frame < 0) throw new ArgumentOutOfRangeException(nameof(frame));
            if (frameLocalSlot < 0)
                throw new ArgumentOutOfRangeException(nameof(frameLocalSlot));
            _catalog.RequireRegisteredTarget(
                context.Target.Target, context.ObservationKind);
            return new U59NativeLayoutRegistration(
                0, context, groupIndex, frame, frameLocalSlot);
        }
    }

    public sealed class U59NativeLayoutProducerTransaction
    {
        private readonly object _gate = new object();
        private readonly U59NativeLayoutSinkGuards _guards;
        private readonly List<U59NativeLayoutRegistration> _registrations =
            new List<U59NativeLayoutRegistration>();
        private readonly HashSet<string> _stableKeys =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly IReadOnlyList<U59NativeLayoutRegistration> _expected;
        private bool _sealed;

        public U59NativeLayoutProducerTransaction(
            U59NativeLayoutSinkGuards guards,
            IEnumerable<U59NativeLayoutRegistration> expectedRegistrations = null)
        {
            _guards = guards ?? throw new ArgumentNullException(nameof(guards));
            _expected = expectedRegistrations == null
                ? Array.Empty<U59NativeLayoutRegistration>()
                : Array.AsReadOnly(expectedRegistrations.ToArray());
        }

        public void Record(
            U59NativeLayoutProducerContext context,
            int groupIndex,
            int frame,
            int frameLocalSlot)
        {
            lock (_gate)
            {
                if (_sealed)
                    throw new InvalidOperationException("A sealed U59 layout transaction cannot emit.");
                U59NativeLayoutRegistration completion = _guards.Validate(
                    context, groupIndex, frame, frameLocalSlot);
                if (!_stableKeys.Add(completion.StableKey))
                    throw new InvalidOperationException(
                        "Duplicate U59 native layout bucket registration is terminal.");
                _registrations.Add(U59NativeLayoutRegistration.Decode(
                    _registrations.Count,
                    completion.ObservationKind,
                    completion.StableKey,
                    completion.BucketType,
                    completion.Name,
                    completion.Rate,
                    completion.GroupIndex,
                    completion.Frame,
                    completion.FrameLocalSlot));
            }
        }

        public U59NativeLayoutManifest Seal(
            CanonicalEpochGeneration generation,
            long layoutEpoch,
            string assemblyFingerprint,
            U59NativeLayoutCursorState cursorState)
        {
            lock (_gate)
            {
                if (_sealed)
                    throw new InvalidOperationException("A U59 layout transaction can seal only once.");
                if (_registrations.Count == 0)
                    throw new InvalidOperationException("A U59 layout transaction has no producer emissions.");
                if (_expected.Count > 0)
                    RequireExpectedLayout();
                _sealed = true;
                return new U59NativeLayoutManifest(
                    assemblyFingerprint, generation, layoutEpoch,
                    _registrations, cursorState);
            }
        }

        private void RequireExpectedLayout()
        {
            if (_registrations.Count != _expected.Count)
                throw new InvalidOperationException("Successor U59 layout registration count diverged.");
            for (int index = 0; index < _expected.Count; index++)
            {
                if (_registrations[index].StableKey != _expected[index].StableKey
                    || _registrations[index].ObservationKind != _expected[index].ObservationKind)
                    throw new InvalidOperationException(
                        "Successor U59 native bucket layout diverged.");
            }
        }
    }
}
