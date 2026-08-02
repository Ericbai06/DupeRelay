using System;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    internal sealed class U59ProductionPresentationPort
        : IProductionPresentationPort
    {
        private readonly NativeMutationGate _mutationGate;

        internal U59ProductionPresentationPort(NativeMutationGate mutationGate)
        {
            _mutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public bool TryPresent(IProductionPresentationMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            _mutationGate.Require(
                NativeMutationAdmission.Presentation,
                "u59.production-presentation");
            return false;
        }
    }
}
