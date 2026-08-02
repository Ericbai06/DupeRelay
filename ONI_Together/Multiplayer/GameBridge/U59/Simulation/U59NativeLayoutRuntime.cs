using System;
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.U59.Simulation
{
    internal sealed class U59NativeLayoutRuntime
    {
        private readonly U59NativeLayoutProductionBinding _binding;
        private bool _collecting;

        internal U59CanonicalSimulationStatePort Simulation { get; }
        internal U59NativeLayoutProducerIngress Ingress { get; }

        internal U59NativeLayoutRuntime(U59HarmonyTargetCatalog harmonyTargets)
        {
            if (harmonyTargets == null)
                throw new ArgumentNullException(nameof(harmonyTargets));
            var layout = new U59NativeLayoutPort();
            Simulation = new U59CanonicalSimulationStatePort(layout);
            U59NativeLayoutProducerTargetCatalog producerTargets =
                harmonyTargets.CreateNativeLayoutProducerTargetCatalog();
            var session = new U59NativeLayoutProductionSession(
                producerTargets,
                new U59NativeLayoutSinkGuards(producerTargets),
                layout,
                U59CanonicalSimulationStatePort.U59FirstpassAssemblySha256);
            Ingress = new U59NativeLayoutProducerIngress(session);
            _binding = new U59NativeLayoutProductionBinding(
                session,
                Simulation,
                Simulation.CaptureUnsealedLiveCursorState);
        }

        internal void BeginCollection()
        {
            if (_collecting)
                throw new InvalidOperationException(
                    "U59 native layout runtime is already collecting.");
            _binding.BindFreshCollection();
            _collecting = true;
        }
    }
}
