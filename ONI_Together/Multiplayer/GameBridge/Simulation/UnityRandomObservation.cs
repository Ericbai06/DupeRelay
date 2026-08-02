using System;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public sealed class UnityRandomObservation
    {
        private readonly byte[] _stateBytes;

        public RandomStreamId ObservationContext { get; }
        public byte[] StateBytes => (byte[])_stateBytes.Clone();

        public UnityRandomObservation(
            RandomStreamId observationContext,
            byte[] stateBytes)
        {
            ObservationContext = observationContext
                ?? throw new ArgumentNullException(nameof(observationContext));
            _stateBytes = stateBytes == null
                ? throw new ArgumentNullException(nameof(stateBytes))
                : (byte[])stateBytes.Clone();
            if (_stateBytes.Length == 0)
                throw new ArgumentException(
                    "Unity random observation cannot be empty.", nameof(stateBytes));
        }
    }
}
