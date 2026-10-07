using System;
using System.Diagnostics;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        private static Exception ContainModTerminalFailure(
            Exception failure,
            string patchName)
        {
            if (failure == null || !IsModFailure(failure))
                return failure;
            StopLoadedWorldAfterTerminalFailure(failure);
            TryLogPatchFailure(patchName, failure);
            if (MultiplayerRuntimeBootstrap.TryReadSessionActivation(out var activation)
                && activation is ProductionSessionActivationOwner owner
                && owner.RequestRecovery(failure))
                return null;
            TryTerminateFailedSession(patchName);
            return null;
        }

        private static bool IsModFailure(Exception failure)
            => failure is HostAuthorityTerminalException
                || failure is ClientSimulationTerminalException
                || failure is NativeTransportTerminalException
                || failure is ProductionCompositionTerminalException
                || failure is NativeMaterializationTerminalException
                || OriginatesFromModAssembly(failure);

        private static bool OriginatesFromModAssembly(Exception failure)
        {
            var trace = new StackTrace(failure, false);
            foreach (StackFrame frame in trace.GetFrames()
                ?? Array.Empty<StackFrame>())
            {
                Type declaringType = frame.GetMethod()?.DeclaringType;
                if (declaringType?.Assembly
                    == typeof(NativeHarmonyBootstrap).Assembly)
                    return true;
            }
            return failure.InnerException != null
                && OriginatesFromModAssembly(failure.InnerException);
        }

        private static void TryTerminateFailedSession(string patchName)
        {
            try
            {
                if (!MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                        out ISessionActivationPort activation))
                    return;
                SessionActivationOutcome outcome = activation.TryTerminate();
                Diagnostics.ProductionLog.LogError(
                    "[patch-boundary] " + patchName
                    + " terminated the multiplayer session: "
                    + outcome.Detail);
            }
            catch (Exception cleanupFailure)
            {
                LogPatchCleanupFailure(patchName, cleanupFailure);
            }
        }

        private static void TryLogPatchFailure(
            string patchName,
            Exception failure)
        {
            try
            {
                // This is the last thing the mod says before the session dies,
                // so it has to say everything. Printing only the outer type and
                // message hid the reason behind every wrapper: a failed build
                // reported "Native entity materialization failed after an
                // observable side effect" and the exception that actually threw
                // -- the one naming the building, the cell, the conflict -- was
                // nowhere in the log. The stack that used to accompany this
                // line came from the teardown path, not from the failure.
                Diagnostics.ProductionLog.LogError(
                    "[patch-boundary] " + patchName
                    + " contained multiplayer failure "
                    + DescribeChain(failure));
                Diagnostics.ProductionLog.LogError(
                    "[patch-boundary] " + patchName + " failure detail: "
                    + failure);
            }
            catch
            {
            }
        }

        /// <summary>
        /// "Outer: message &lt;- Inner: message &lt;- ..." on one greppable line.
        /// </summary>
        private static string DescribeChain(Exception failure)
        {
            var text = new System.Text.StringBuilder();
            for (Exception current = failure;
                 current != null;
                 current = current.InnerException)
            {
                if (text.Length > 0) text.Append(" <- ");
                text.Append(current.GetType().Name)
                    .Append(": ")
                    .Append(current.Message);
            }
            return text.ToString();
        }

        private static void LogPatchCleanupFailure(
            string patchName,
            Exception failure)
        {
            try
            {
                Diagnostics.ProductionLog.LogError(
                    "[patch-boundary] " + patchName
                    + " cleanup failed: " + failure.Message);
            }
            catch
            {
            }
        }
    }
}
