using System.Collections;
using System.Reflection;
using ONI_Together.Multiplayer.Integration.Transport;
using Steamworks;

namespace ONI_Together.HeadlessTests;

internal static class SteamCallbackCleanupRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            StopsUnregisterTheirOwnCallback();
            Console.WriteLine("PASS Steam callback cleanup regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL Steam callback cleanup regression: " + error);
            return 1;
        }
    }

    private static void StopsUnregisterTheirOwnCallback()
    {
        Assembly assembly = typeof(NativeIngress).Assembly;
        Type lifecycle = assembly.GetType("ONI_Together.Multiplayer.Integration.Transport.Native.Steam.SteamworksNativeTransportLifecycle", true)!;
        Type allocator = assembly.GetType("ONI_Together.Multiplayer.Integration.Transport.Native.Lan.NativeConnectionGenerationAllocator", true)!;
        Type dispatcher = typeof(Callback<>).Assembly.GetType("Steamworks.CallbackDispatcher", true)!;
        var registry = (IDictionary)dispatcher.GetField("m_registeredCallbacks", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        int Count() => registry.Values.Cast<IList>().Sum(list => list.Count);
        int baseline = Count();
        using var unrelated = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(_ => { });
        var callbacks = new List<Callback<SteamNetConnectionStatusChangedCallback_t>>();
        try
        {
            for (int cycle = 0; cycle < 20; cycle++)
            {
                object owner = Activator.CreateInstance(lifecycle, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { new NativeIngress(new CanonicalWireIngressSlot()), Activator.CreateInstance(allocator, true)! }, null)!;
                var handler = (Callback<SteamNetConnectionStatusChangedCallback_t>.DispatchDelegate)Delegate.CreateDelegate(
                    typeof(Callback<SteamNetConnectionStatusChangedCallback_t>.DispatchDelegate), owner,
                    lifecycle.GetMethod("OnConnectionStatusChanged", BindingFlags.Instance | BindingFlags.NonPublic)!);
                var callback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(handler);
                callbacks.Add(callback);
                lifecycle.GetField("_statusCallback", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, callback);
                if (Count() != baseline + 2) throw new InvalidOperationException("SDK callback registration was not observed");
                // No native sockets are opened: this invokes the production Stop
                // against the real SDK registry, including a repeated stop.
                MethodInfo stop = lifecycle.GetMethod("StopNative", BindingFlags.Instance | BindingFlags.NonPublic)!;
                stop.Invoke(owner, null);
                stop.Invoke(owner, null);
                if (Count() != baseline + 1)
                    throw new InvalidOperationException("stopped session remains in SDK dispatcher at cycle " + cycle);
                if (!registry.Values.Cast<IList>().Any(list => list.Contains(unrelated)))
                    throw new InvalidOperationException("stop removed another owner's callback");
            }
        }
        finally
        {
            foreach (var callback in callbacks) callback.Dispose();
        }
    }
}
