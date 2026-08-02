#if DEBUG
using System;
using System.Runtime.InteropServices;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59UnityRandomObservationAdapter
    {
        public UnityRandomObservation Capture(RandomStreamId observationContext)
        {
            if (observationContext == null)
                throw new ArgumentNullException(nameof(observationContext));
            UnityEngine.Random.State state = UnityEngine.Random.state;
            int size = Marshal.SizeOf<UnityEngine.Random.State>();
            byte[] bytes = new byte[size];
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(state, buffer, false);
                Marshal.Copy(buffer, bytes, 0, size);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return new UnityRandomObservation(observationContext, bytes);
        }
    }
}
#endif
