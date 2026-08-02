using System;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionAuthorityDispatchInput
    {
        internal AuthenticatedAuthorityTransportRequest Request { get; }
        internal P13AuthenticatedTransportConnection Connection { get; }

        internal ProductionAuthorityDispatchInput(
            AuthenticatedAuthorityTransportRequest request,
            P13AuthenticatedTransportConnection connection)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
            Connection = connection
                ?? throw new ArgumentNullException(nameof(connection));
        }
    }
}
