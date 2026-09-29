using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

namespace ONI_Together.HeadlessTests;

internal static class SteamHostConnectionCleanupRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            VerifyProductionCallbackAndRemoval();
            Console.WriteLine("PASS Steam host connection cleanup regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL Steam host connection cleanup regression: " + error);
            return 1;
        }
    }

    private static void VerifyProductionCallbackAndRemoval()
    {
        string directory = Path.Combine(FindRoot(), "ONI_Together/Networking/Transport/Steamworks");
        var methods = new[] { "SteamworksNativeTransportLifecycle.cs", "SteamworksNativeTransportLifecycle.Carriers.cs" }
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, file)))
                .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();
        string[] selected = { "HandleConnectionStatus", "IsHostMode", "IsHostConnection", "RemoveHostCarrier", "ShouldRemoveCarrier" };
        string source = """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            public enum ESteamNetworkingConnectionState {
                k_ESteamNetworkingConnectionState_None, k_ESteamNetworkingConnectionState_Connecting,
                k_ESteamNetworkingConnectionState_Connected, k_ESteamNetworkingConnectionState_ClosedByPeer,
                k_ESteamNetworkingConnectionState_ProblemDetectedLocally }
            public struct HSteamNetConnection { public uint m_HSteamNetConnection; }
            public struct HSteamListenSocket { public uint m_HSteamListenSocket; }
            public struct Info {
                public ESteamNetworkingConnectionState m_eState;
                public HSteamListenSocket m_hListenSocket;
                public int m_eEndReason;
                public string m_szEndDebug, m_szConnectionDescription;
            }
            public struct SteamNetConnectionStatusChangedCallback_t { public HSteamNetConnection m_hConn; public Info m_info; }
            public class NativeTransportFaultDetails { public NativeTransportFaultDetails(string s, int r, string d, string c) {} }
            public enum TransportFaultCause { NativeCarrierClosed }
            public class NativeTransportCarrier { public int Identity = 9; }
            public interface INativeCarrierEventSink { bool TryRemoveCarrier(int id); }
            public sealed class Fixture : INativeCarrierEventSink {
                private object _gate = new object();
                private HSteamListenSocket _listenSocket = new HSteamListenSocket { m_HSteamListenSocket = 8 };
                private Dictionary<uint, NativeTransportCarrier> _hostCarriers = new Dictionary<uint, NativeTransportCarrier>();
                private INativeCarrierEventSink _carrierEvents;
                public int Closed, Removed, Accepted, Registered, Resets;
                public bool ThrowOnRemoval;
                public Fixture() { _carrierEvents = this; }
                public bool TryRemoveCarrier(int id) {
                    if (Monitor.IsEntered(_gate)) throw new Exception("observer called inside transport lock");
                    Removed++;
                    if (ThrowOnRemoval) throw new ApplicationException("observer failed");
                    return true;
                }
                private void Close(HSteamNetConnection c, string reason) {
                    if (Monitor.IsEntered(_gate)) throw new Exception("native close inside transport lock");
                    Closed++;
                }
                private void ResetWireReassemblerLocked(uint c) { Resets++; }
                private void ResetWireReassembler(HSteamNetConnection c) {}
                private void AcceptHostConnection(HSteamNetConnection c) { Accepted++; }
                private void RegisterHostCarrier(HSteamNetConnection c, ulong id) { Registered++; }
                private void RegisterClientHostCarrier(HSteamNetConnection c, ulong id) { throw new Exception("unexpected client route"); }
                private bool IsCurrentClientConnection(HSteamNetConnection c) { return false; }
                private ulong RemoteId(SteamNetConnectionStatusChangedCallback_t d) { return 1; }
                private void ReportTerminal(TransportFaultCause c, NativeTransportFaultDetails d) { throw new Exception("host terminated"); }
                public void Event(uint listener, int state) {
                    HandleConnectionStatus(new SteamNetConnectionStatusChangedCallback_t {
                        m_hConn = new HSteamNetConnection { m_HSteamNetConnection = 7 },
                        m_info = new Info { m_hListenSocket = new HSteamListenSocket { m_HSteamListenSocket = listener }, m_eState = (ESteamNetworkingConnectionState)state }
                    });
                }
                public void Known() { _hostCarriers.Add(7, new NativeTransportCarrier()); }
            """ + string.Join("\n", methods.Where(m => selected.Contains(m.Identifier.ValueText))) + "\n}";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("SteamCleanup_" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(source) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
        Type type = Assembly.Load(stream.ToArray()).GetType("Fixture")!;
        object New() => Activator.CreateInstance(type)!;
        void Event(object f, uint listener, int state) => type.GetMethod("Event")!.Invoke(f, new object[] { listener, state });
        int Count(object f, string name) => (int)type.GetField(name)!.GetValue(f)!;
        void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        // An accepted peer and a peer that departed before carrier registration
        // both own a Steam connection requiring explicit local destruction.
        foreach (bool known in new[] { true, false })
        foreach (int state in new[] { 3, 4 })
        {
            object f = New();
            if (known) type.GetMethod("Known")!.Invoke(f, null);
            Event(f, 8, state);
            Check(Count(f, "Closed") == 1, "ended connection was leaked; registered=" + known);
            Check(Count(f, "Removed") == (known ? 1 : 0), "carrier departure count changed");
            Event(f, 8, 0);
            Check(Count(f, "Removed") == (known ? 1 : 0), "destruction callback repeated departure");
        }
        foreach (uint other in new uint[] { 0, 99 })
        foreach (int state in new[] { 0, 1, 2, 3, 4 })
        {
            object f = New();
            Event(f, other, state);
            Check(Count(f, "Closed") + Count(f, "Accepted") + Count(f, "Registered") + Count(f, "Resets") == 0,
                "callback for another listener affected this session");
        }
        object throwing = New();
        type.GetMethod("Known")!.Invoke(throwing, null);
        type.GetField("ThrowOnRemoval")!.SetValue(throwing, true);
        try { Event(throwing, 8, 3); }
        catch (TargetInvocationException e) when (e.InnerException is ApplicationException) { }
        Check(Count(throwing, "Closed") == 1, "observer failure skipped native resource cleanup");
        object live = New();
        Event(live, 8, 1);
        Event(live, 8, 2);
        Check(Count(live, "Accepted") == 1 && Count(live, "Registered") == 1 && Count(live, "Closed") == 0,
            "valid incoming connection no longer reaches admission");
    }

    private static string FindRoot()
    {
        for (var path = new DirectoryInfo(AppContext.BaseDirectory); path != null; path = path.Parent)
            if (File.Exists(Path.Combine(path.FullName, "ONI_Together.sln"))) return path.FullName;
        throw new DirectoryNotFoundException("repository root");
    }
}
