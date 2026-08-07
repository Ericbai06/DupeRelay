using System;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    internal sealed class NativeProductionPresentationPort
        : IProductionPresentationPort
    {
        private readonly NativeMutationGate _mutationGate;

        internal NativeProductionPresentationPort(NativeMutationGate mutationGate)
        {
            _mutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public bool TryPresent(IProductionPresentationMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            _mutationGate.Require(
                NativeMutationAdmission.Presentation,
                "native.production-presentation");
            return false;
        }
    }
}
