using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Transport;
using Riptide;
using RiptideClient = Riptide.Client;
using RiptideMessage = Riptide.Message;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    internal sealed partial class RiptideNativeTransportLifecycle
    {
        private void RegisterHostCarrier(Connection connection)
        {
            if (connection == null) return;
            RiptideHostTransportConfiguration configuration;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                configuration = _hostConfiguration;
                carriers = _carrierEvents;
                if (_hostCarriers.ContainsKey(connection)) return;
            }
            if (connection.Id == 0 || configuration == null || carriers == null)
                return;
            var identity = new TrustedTransportIdentity(
                connection.Id,
                senderIsHost: false,
                _connectionGenerations.Next(),
                configuration.SessionEpoch);
            var carrier = new NativeTransportCarrier(identity, connection);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                DisconnectHostConnection(connection);
                return;
            }
            lock (_gate) _hostCarriers[connection] = carrier;
        }

        private bool RegisterClientHostCarrier(
            Connection connection,
            TrustedTransportIdentity identity)
        {
            if (connection == null || identity == null) return false;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                if (_clientHostCarrier != null)
                    return ReferenceEquals(connection, _clientConnection);
                carriers = _carrierEvents;
            }
            if (!IsExpectedClientHost(identity, connection)) return false;
            var carrier = new NativeTransportCarrier(identity, connection);
            if (carriers == null || !carriers.TryRegisterCarrier(carrier))
                return false;
            lock (_gate)
            {
                if (!ReferenceEquals(connection, _client?.Connection))
                {
                    carriers.TryRemoveCarrier(carrier.Identity);
                    return false;
                }
                _clientConnection = connection;
                _clientHostCarrier = carrier;
                return true;
            }
        }

        private void RemoveHostCarrier(Connection connection)
        {
            NativeTransportCarrier carrier = null;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                if (connection != null)
                    _hostCarriers.TryGetValue(connection, out carrier);
                if (carrier != null) _hostCarriers.Remove(connection);
                carriers = _carrierEvents;
            }
            if (carrier != null) carriers?.TryRemoveCarrier(carrier.Identity);
        }

        private bool TryGetHostCarrier(
            Connection connection,
            out TrustedTransportIdentity identity)
        {
            lock (_gate)
            {
                identity = null;
                if (connection == null
                    || !_hostCarriers.TryGetValue(
                        connection, out NativeTransportCarrier carrier)
                    || !ReferenceEquals(carrier.Connection, connection)
                    || !IsExpectedHostPeer(
                        carrier.Identity, connection, _hostConfiguration))
                {
                    return false;
                }
                identity = carrier.Identity;
                return true;
            }
        }

        private bool TryGetClientHostCarrier(
            Connection connection,
            out TrustedTransportIdentity identity)
        {
            lock (_gate)
            {
                identity = null;
                NativeTransportCarrier carrier = _clientHostCarrier;
                if (!ReferenceEquals(connection, _clientConnection)
                    || !ReferenceEquals(connection, _client?.Connection)
                    || carrier == null
                    || !ReferenceEquals(carrier.Connection, connection)
                    || !IsExpectedClientHost(
                        carrier.Identity, connection))
                {
                    return false;
                }
                identity = carrier.Identity;
                return true;
            }
        }

        private void DispatchFramed(
            byte[] raw,
            TrustedTransportIdentity source)
        {
            RiptideFrameResult result = RiptideFrameCodec.Accept(
                raw, source, out byte[] complete);
            if (result == RiptideFrameResult.Rejected)
            {
                ProductionLog.LogWarning(
                    "[/Riptide] a received frame was rejected by the frame codec.");
                return;
            }
            if (result != RiptideFrameResult.Complete)
                return;
            ProductionLog.Log(
                "[/Riptide] received a complete " + complete.Length + " byte message.");
            CanonicalWireIngressResult ingress = _ingress.Dispatch(complete, source);
            if (ingress == CanonicalWireIngressResult.Rejected)
                ProductionLog.LogWarning(
                    "[/Riptide] a complete frame was rejected by the canonical"
                    + " wire ingress.");
            if (ingress == CanonicalWireIngressResult.Terminal)
                ReportTerminal();
        }

        private bool TrySendNative(Connection connection, RiptideMessage message)
        {
            Server server;
            RiptideClient client;
            bool hostCarrier;
            bool clientCarrier;
            lock (_gate)
            {
                server = _server;
                client = _client;
                hostCarrier = connection != null && _hostCarriers.ContainsKey(connection);
                clientCarrier = connection != null
                    && ReferenceEquals(connection, _clientConnection)
                    && _clientHostCarrier != null;
            }
            try
            {
                if (server != null && hostCarrier)
                {
                    server.Send(message, connection);
                    return true;
                }
                if (client != null && clientCarrier && client.IsConnected)
                {
                    client.Send(message);
                    return true;
                }
            }
            catch (Exception exception)
            {
                ReportTerminal();
                ProductionLog.LogWarning(
                    "[/Riptide] Native send failed: "
                    + exception.GetBaseException().Message);
            }
            return false;
        }

        private bool TrySendCanonical(
            NativeTransportCarrier carrier,
            Connection connection,
            byte[] bytes)
        {
            if (!IsExactCarrier(carrier, connection))
            {
                ProductionLog.LogWarning(
                    "[/Riptide] send dropped: the carrier is not exact for its"
                    + " connection (" + bytes.Length + " bytes).");
                return false;
            }
            if (bytes.Length <= RiptideFrameCodec.MaxNativePayloadBytes)
            {
                bool sentRaw = SendCanonicalFrame(connection, bytes);
                ProductionLog.Log(
                    "[/Riptide] sent unframed " + bytes.Length + " bytes: " + sentRaw);
                return sentRaw;
            }
            if (!RiptideFrameCodec.TryCreateFrames(bytes, out List<byte[]> frames))
            {
                ProductionLog.LogWarning(
                    "[/Riptide] send dropped: " + bytes.Length
                    + " bytes could not be framed.");
                return false;
            }
            var queued = new PendingOutboundSend(connection, frames);
            int queuedBytes = queued.RemainingBytes;
            lock (_gate)
            {
                if (_outboundQueuedBytes
                    > RiptideTransportDefaults.MaximumQueuedOutboundBytes
                        - queuedBytes)
                {
                    ProductionLog.LogWarning(
                        "[/Riptide] send dropped: the outbound queue is full ("
                        + _outboundQueuedBytes + " bytes queued, " + queuedBytes
                        + " bytes offered).");
                    return false;
                }
                _outbound.Enqueue(queued);
                _outboundQueuedBytes += queuedBytes;
            }
            ProductionLog.Log(
                "[/Riptide] queued " + bytes.Length + " bytes as "
                + frames.Count + " frames.");
            return true;
        }

        // Frames leave at a bounded rate per pump. A refusal mid-transfer means
        // the peer is already gone, so the remainder is discarded rather than
        // faulting a session that has nowhere left to send it.
        private void DrainOutbound()
        {
            int budget = RiptideTransportDefaults.OutboundFrameBytesPerPump;
            while (budget > 0)
            {
                PendingOutboundSend pending;
                byte[] frame;
                lock (_gate)
                {
                    if (_outbound.Count == 0) return;
                    pending = _outbound.Peek();
                    frame = pending.Current;
                }
                if (!SendCanonicalFrame(pending.Connection, frame))
                {
                    int abandoned;
                    lock (_gate)
                    {
                        abandoned = pending.RemainingBytes;
                        if (_outbound.Count > 0
                            && ReferenceEquals(_outbound.Peek(), pending))
                            _outbound.Dequeue();
                        _outboundQueuedBytes -= abandoned;
                        if (_outboundQueuedBytes < 0) _outboundQueuedBytes = 0;
                    }
                    ProductionLog.LogWarning(
                        "[/Riptide] send abandoned: frame " + pending.Index + " of "
                        + pending.FrameCount + " was refused (" + abandoned
                        + " bytes left).");
                    continue;
                }
                budget -= frame.Length;
                lock (_gate)
                {
                    _outboundQueuedBytes -= frame.Length;
                    if (_outboundQueuedBytes < 0) _outboundQueuedBytes = 0;
                    bool more = pending.Advance();
                    if (more)
                    {
                        // Pairs with the receiver's assembly progress so a
                        // stalled transfer can be blamed on a side.
                        if (pending.Index
                            % RiptideTransportDefaults.OutboundProgressFrameInterval == 0)
                            ProductionLog.Log(
                                "[/Riptide] sending " + pending.Index + "/"
                                + pending.FrameCount + " frames.");
                    }
                    else if (_outbound.Count > 0
                        && ReferenceEquals(_outbound.Peek(), pending))
                    {
                        _outbound.Dequeue();
                        ProductionLog.Log(
                            "[/Riptide] sent " + pending.FrameCount + " frames.");
                    }
                }
            }
        }

        private sealed class PendingOutboundSend
        {
            private readonly List<byte[]> _frames;
            internal Connection Connection { get; }
            internal int Index { get; private set; }
            internal int FrameCount => _frames.Count;
            internal byte[] Current => _frames[Index];

            internal int RemainingBytes
            {
                get
                {
                    int remaining = 0;
                    for (int index = Index; index < _frames.Count; index++)
                        remaining += _frames[index].Length;
                    return remaining;
                }
            }

            internal PendingOutboundSend(Connection connection, List<byte[]> frames)
            {
                Connection = connection;
                _frames = frames;
            }

            /// <summary>Advances to the next frame; false once none remain.</summary>
            internal bool Advance() => ++Index < _frames.Count;
        }

        private bool SendCanonicalFrame(Connection connection, byte[] bytes)
        {
            RiptideMessage message = RiptideMessage.Create(
                MessageSendMode.Reliable, RiptideTransportDefaults.NativeMessageId);
            message.AddBytes(bytes);
            return TrySendNative(connection, message);
        }

        private bool IsExactCarrier(
            NativeTransportCarrier carrier,
            Connection connection)
        {
            lock (_gate)
            {
                bool exactHost = _hostCarriers.TryGetValue(
                    connection, out NativeTransportCarrier host)
                    && ReferenceEquals(carrier, host)
                    && ReferenceEquals(carrier.Connection, connection)
                    && IsExpectedHostPeer(
                        carrier.Identity, connection, _hostConfiguration);
                bool exactClient = ReferenceEquals(connection, _clientConnection)
                    && ReferenceEquals(connection, _client?.Connection)
                    && ReferenceEquals(carrier, _clientHostCarrier)
                    && ReferenceEquals(carrier.Connection, connection)
                    && IsExpectedClientHost(
                        carrier.Identity, connection);
                return exactHost || exactClient;
            }
        }

        private static bool IsExpectedHostPeer(
            TrustedTransportIdentity identity,
            Connection connection,
            RiptideHostTransportConfiguration configuration)
        {
            return identity != null && connection != null && configuration != null
                && connection.Id != 0
                && !identity.SenderIsHost
                && identity.AuthenticatedSenderId == connection.Id
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch == configuration.SessionEpoch;
        }

        private static bool IsExpectedClientHost(
            TrustedTransportIdentity identity,
            Connection connection)
        {
            return identity != null && connection != null
                && identity.SenderIsHost
                && identity.AuthenticatedSenderId
                    == ClientTransportIdentityDefaults.HostCarrierSenderId
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch
                    == ClientTransportIdentityDefaults.UnboundSessionEpoch;
        }

        private static bool IsWireCategory(WirePayloadCategory category)
            => category is WirePayloadCategory.SessionControl
                or WirePayloadCategory.Authority
                or WirePayloadCategory.ClientIntent
                or WirePayloadCategory.Ready
                or WirePayloadCategory.SnapshotTransfer;

        private bool IsCurrentServer(Server server)
        {
            lock (_gate) return server != null && ReferenceEquals(server, _server);
        }

        private bool IsCurrentClient(RiptideClient client)
        {
            lock (_gate) return client != null && ReferenceEquals(client, _client);
        }

        private void DisconnectHostConnection(Connection connection)
        {
            Server server;
            lock (_gate) server = _server;
            if (server != null && connection != null)
                server.DisconnectClient(connection);
        }

        private void DetachAndStop(Server server, RiptideClient client)
        {
            if (server != null)
            {
                server.MessageReceived -= OnHostMessageReceived;
                server.ClientConnected -= OnHostClientConnected;
                server.ClientDisconnected -= OnHostClientDisconnected;
                server.ConnectionFailed -= OnHostConnectionFailed;
                if (server.IsRunning) server.Stop();
            }
            if (client != null)
            {
                client.Connected -= OnClientConnected;
                client.ConnectionFailed -= OnClientConnectionFailed;
                client.Disconnected -= OnClientDisconnected;
                client.MessageReceived -= OnClientMessageReceived;
                if (!client.IsNotConnected) client.Disconnect();
            }
        }
    }
}
