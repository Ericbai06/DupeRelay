using System;
using ONI_Together.Multiplayer.GameBridge.Composition;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    public sealed class ProductionPresentationPlane : IProductionPresentationPort
    {
        public bool TryPresent(IProductionPresentationMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            return false;
        }
    }
}
